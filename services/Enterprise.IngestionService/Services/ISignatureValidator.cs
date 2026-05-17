namespace Enterprise.IngestionService.Services
{
    public interface ISignatureValidator
    {
        bool IsValidSignature(string payload, string signatureHeader);
    }
}
