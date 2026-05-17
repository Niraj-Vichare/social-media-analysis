using Enterprise.CreatorService.Models;
using Enterprise.CreatorService.Repositories;

namespace Enterprise.CreatorService.Services
{
    public class TokenRefreshService:BackgroundService
    {
        private readonly ILogger<TokenRefreshService> _logger;
        private readonly IServiceProvider _serviceProvider;
        private readonly IHttpClientFactory _httpClientFactory;

        private static readonly TimeSpan _interval = TimeSpan.FromHours(1);

        // Refresh tokens expiring within 24 hours
        private const int RefreshWithinHours = 24;  

        public TokenRefreshService(ILogger<TokenRefreshService> logger, IServiceProvider serviceProvider, IHttpClientFactory httpClientFactory)
        {
            _logger = logger;
            _serviceProvider = serviceProvider;
            _httpClientFactory = httpClientFactory;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("TokenRefreshService started.");

            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await RefreshTokensAsync(stoppingToken);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error refreshing tokens.");
                }

                await Task.Delay(_interval, stoppingToken);
            }

            _logger.LogInformation("TokenRefreshService stopped.");
        }

        private async Task RefreshTokensAsync(CancellationToken ct)
        {
            using var scope = _serviceProvider.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<ICreatorRepository>();

            var expiringTokens = await repo.GetExpiringTokensAsync(RefreshWithinHours, ct);
            _logger.LogInformation("Found {Count} tokens expiring within {Hours} hours.", expiringTokens.Count, RefreshWithinHours);

            foreach (var token in expiringTokens)
            {
                try
                {
                    // Placeholder: Call Instagram API to refresh token
                    await RefreshTokenWithInstagramAsync(token,repo,ct);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error refreshing token for CreatorId {CreatorId}.", token.CreatorId);
                }
            }
        }

        private async Task RefreshTokenWithInstagramAsync(CreatorToken creatorToken,ICreatorRepository creatorRepository,CancellationToken ct)
        {
            // Placeholder implementation - replace with actual Instagram API call
            try
            {
                var client = _httpClientFactory.CreateClient("InstagramApi");
                var url = $"https://graph.instagram.com/refresh_access_token?grant_type=ig_refresh_token&access_token={creatorToken.AccessToken}";
                var response = await client.GetAsync(url, ct);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning(
                        "Token refresh failed for creator {CreatorId} status={Status}",
                        creatorToken.CreatorId, response.StatusCode);

                    // Invalidate so dashboard shows warning
                    await creatorRepository.InvalidateTokenAsync(creatorToken.CreatorId, ct);
                    return;
                }

                var json = await response.Content.ReadFromJsonAsync<InstagramTokenResponse>(cancellationToken: ct);

                if (json is null) return;

                creatorToken.AccessToken = json.AccessToken;
                creatorToken.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(json.ExpiresIn);
                creatorToken.RefreshedAt = DateTimeOffset.UtcNow;
                creatorToken.IsValid = true;

                await creatorRepository.UpdateTokenAsync(creatorToken, ct);

                _logger.LogInformation(
                    "Token refreshed for creator {CreatorId} new_expiry={ExpiresAt}",
                    creatorToken.CreatorId, creatorToken.ExpiresAt);


            }
            catch(Exception ex)
            {
                _logger.LogError(ex,"Exception refreshing token for creator {CreatorId}", creatorToken.CreatorId);
            }
        }

        private record InstagramTokenResponse(string AccessToken,string TokenType,int ExpiresIn);



    }
}
