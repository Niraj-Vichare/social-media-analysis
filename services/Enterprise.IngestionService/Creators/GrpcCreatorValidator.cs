using System.Globalization;
using Enterprise.CreatorService.Protos;
using Enterprise.IngestionService.Configuration;
using Grpc.Core;
using Microsoft.Extensions.Options;
using CreatorGrpcClient = Enterprise.CreatorService.Protos.CreatorService.CreatorServiceClient;

namespace Enterprise.IngestionService.Creators;

/// <summary>
/// <see cref="ICreatorValidator"/> over creator-service gRPC (audit BE-S-07, X-15/X-16).
/// Every attempt carries a deadline; only <c>UNAVAILABLE</c> and <c>DEADLINE_EXCEEDED</c> are retried, with exponential
/// backoff and ±20 % jitter. <c>is_valid=false</c>/<c>is_active=false</c> (and a legacy <c>NOT_FOUND</c>) mean
/// "not a creator". Anything else — retries exhausted, other status codes, a non-integer <c>creator_id</c> — throws
/// <see cref="CreatorServiceUnavailableException"/>.
/// </summary>
public sealed class GrpcCreatorValidator(
    CreatorGrpcClient client,
    IOptions<CreatorServiceOptions> options,
    TimeProvider time,
    ILogger<GrpcCreatorValidator> logger) : ICreatorValidator
{
    private const double JitterFraction = 0.2;
    private readonly CreatorServiceOptions _options = options.Value;

    public async Task<CreatorValidation> ValidateAsync(string instagramAccountId, CancellationToken ct)
    {
        var maxAttempts = Math.Max(1, _options.CreatorMaxAttempts);
        var request = new ValidateCreatorRequest { InstagramUserId = instagramAccountId };

        for (var attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var deadline = time.GetUtcNow().UtcDateTime.AddSeconds(_options.CreatorDeadlineSeconds);
                var response = await client.ValidateCreatorAsync(request, deadline: deadline, cancellationToken: ct);
                return Interpret(response);
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
            {
                // Spec says unknown creators are is_valid=false, but tolerate NOT_FOUND from older servers.
                return CreatorValidation.Invalid;
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled && ct.IsCancellationRequested)
            {
                throw new OperationCanceledException("Webhook request was cancelled.", ex, ct);
            }
            catch (RpcException ex) when (IsTransient(ex.StatusCode) && attempt < maxAttempts)
            {
                var delay = BackoffDelay(attempt);
                logger.LogWarning("ValidateCreator attempt {Attempt}/{MaxAttempts} failed with {StatusCode}; retrying in {DelayMs} ms",
                    attempt, maxAttempts, ex.StatusCode, (int)delay.TotalMilliseconds);
                await Task.Delay(delay, time, ct);
            }
            catch (RpcException ex)
            {
                logger.LogError("ValidateCreator failed with {StatusCode} after {Attempt} attempt(s)", ex.StatusCode, attempt);
                throw new CreatorServiceUnavailableException($"creator-service call failed with {ex.StatusCode}.", ex);
            }
        }
    }

    private CreatorValidation Interpret(ValidateCreatorResponse response)
    {
        if (!response.IsValid || !response.IsActive)
            return CreatorValidation.Invalid;

        if (int.TryParse(response.CreatorId, NumberStyles.None, CultureInfo.InvariantCulture, out var creatorId) && creatorId >= 1)
            return CreatorValidation.Valid(creatorId);

        // A valid creator without a usable integer id is a creator-service contract bug: fail (Meta retries) rather
        // than drop the comment or invent an id.
        logger.LogError("ValidateCreator returned is_valid=true with a non-integer creator_id");
        throw new CreatorServiceUnavailableException("creator-service returned an invalid creator_id.");
    }

    private static bool IsTransient(StatusCode code) => code is StatusCode.Unavailable or StatusCode.DeadlineExceeded;

    private TimeSpan BackoffDelay(int attempt)
    {
        var baseMs = Math.Max(0, _options.CreatorRetryBaseDelayMs) * Math.Pow(2, attempt - 1);
        var jitter = 1 + (Random.Shared.NextDouble() * 2 - 1) * JitterFraction;
        return TimeSpan.FromMilliseconds(baseMs * jitter);
    }
}
