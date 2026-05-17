using Enterprise.CreatorService.Protos;

namespace Enterprise.IngestionService.Services
{
    public interface ICreatorServiceClient
    {
        Task<ValidateCreatorResponse> ValidateCreatorAsync(string instagramUserId);
    }
}
