using Enterprise.IngestionService.Models;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using System.Text;

namespace Enterprise.IngestionService.Services
{
    public class SignatureValidator : ISignatureValidator
    {
        private readonly MetaSettings metaSettings;
        public SignatureValidator(IOptions<MetaSettings> metaSettings)
        {
            this.metaSettings = metaSettings.Value;
        }
        public bool IsValidSignature(string payload, string signatureHeader)
        {
            // Header format: "sha256=<hash>"
            if (!signatureHeader.StartsWith("sha256="))
                return false;

            var receivedHash = signatureHeader["sha256=".Length..];

            var keyBytes = Encoding.UTF8.GetBytes(metaSettings.AppSecret);
            var payloadBytes = Encoding.UTF8.GetBytes(payload);

            using var hmac = new HMACSHA256(keyBytes);
            var computedHash = hmac.ComputeHash(payloadBytes);
            var computedHex = Convert.ToHexString(computedHash).ToLower();

            // Constant time comparison — prevents timing attacks
            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(computedHex),
                Encoding.UTF8.GetBytes(receivedHash.ToLower()));
        }
    }
}
