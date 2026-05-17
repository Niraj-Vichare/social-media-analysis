using Enterprise.CreatorService.Protos;

namespace Enterprise.IngestionService.Services
{
    public class CreatorServiceClient:ICreatorServiceClient
    {
        private readonly Enterprise.CreatorService.Protos.CreatorService.CreatorServiceClient _client;
        private readonly ILogger<CreatorServiceClient> _logger;

        public CreatorServiceClient(Enterprise.CreatorService.Protos.CreatorService.CreatorServiceClient creatorService,ILogger<CreatorServiceClient> logger)
        {
            _client = creatorService;
            _logger = logger;
        }

        public async Task<ValidateCreatorResponse> ValidateCreatorAsync(string userId)
        {
            try
            {
                var request = new ValidateCreatorRequest
                {
                    InstagramUserId = userId 
                };

                var response = await _client.ValidateCreatorAsync(request);

                return new ValidateCreatorResponse
                {
                    CreatorId = response.CreatorId.ToString(),
                    IsValid = response.IsValid,
                    Username = response.Username,
                    IsActive = response.IsActive
                };
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error validating creator with userId: {UserId}", userId);
                return new ValidateCreatorResponse
                {
                    IsValid = false,
                    IsActive = false,
                };
            }
        }
    }
}
