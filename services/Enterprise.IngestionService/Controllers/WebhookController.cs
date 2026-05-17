using Enterprise.IngestionService.Models;
using Enterprise.IngestionService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Enterprise.IngestionService.Controllers
{
    [ApiController]
    [Route("webhook")]
    public class WebhookController : ControllerBase
    {
        private readonly IWebhookService _webhookService;
        private readonly ISignatureValidator _validator;
        private readonly MetaSettings _settings;
        private readonly ILogger<WebhookController> _logger;

        public WebhookController(IWebhookService webhookService,ISignatureValidator validator,IOptions<MetaSettings> settings,ILogger<WebhookController> logger)
        {
            _webhookService = webhookService;
            _validator = validator;
            _settings = settings.Value;
            _logger = logger;
        }


        /// <summary>
        /// Meta calls this once to verify your endpoint is real.
        /// Must respond with hub.challenge or Meta won't send webhooks.
        /// </summary>
        [HttpGet]
        public IActionResult Verify([FromQuery(Name = "hub.mode")] string mode,[FromQuery(Name = "hub.verify_token")] string token,[FromQuery(Name = "hub.challenge")] string challenge)
        {
            if (mode == "subscribe" && token == _settings.VerifyToken)
                return Ok(challenge);

            return Unauthorized();
        }

        /// <summary>
        /// Meta POSTs comment events here.
        /// Must return 200 within 5s or Meta retries.
        /// Signature is verified before any processing.
        /// </summary>
        [HttpPost]
        public async Task<IActionResult> Receive(
            [FromBody] WebhookPayload payload,
            [FromHeader(Name = "X-Hub-Signature-256")] string signature,
            CancellationToken ct)
        {
            // Read raw body for signature validation
            // Must read before model binding consumes the stream
            var rawBody = await new StreamReader(Request.Body)
                .ReadToEndAsync(ct);

            if (!_validator.IsValidSignature(rawBody, signature))
            {
                _logger.LogWarning("Invalid webhook signature rejected");
                return Unauthorized();
            }

            // Fire and forget — return 200 to Meta immediately
            // Processing happens in background
            _ = Task.Run(() =>
                _webhookService.ProcessAsync(payload, ct), ct);

            return Ok();
        }
    }
}
