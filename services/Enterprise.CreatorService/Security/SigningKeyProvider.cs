using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace Enterprise.CreatorService.Security;

/// <summary>
/// Holds the RSA key that signs access tokens (TARGET_SPEC §2). Loaded from the PEM at <c>Jwt:PrivateKeyPath</c>.
/// If the file is missing it is generated and persisted only in Development, Demo or Testing; any other environment
/// refuses to start. The private key is never logged or exposed; only the public part is published via JWKS.
/// </summary>
public sealed class SigningKeyProvider : IDisposable
{
    /// <summary>Minimum accepted RSA modulus size.</summary>
    public const int MinimumKeySizeBits = 2048;

    private static readonly string[] GenerationAllowedEnvironments = ["Development", "Demo", "Testing"];

    private readonly RSA _rsa;

    private SigningKeyProvider(RSA rsa, bool generated, string path)
    {
        _rsa = rsa;
        Generated = generated;
        KeyPath = path;

        var publicParameters = rsa.ExportParameters(includePrivateParameters: false);
        KeyId = Base64UrlEncoder.Encode(new RsaSecurityKey(publicParameters).ComputeJwkThumbprint());
        SigningCredentials = new SigningCredentials(new RsaSecurityKey(rsa) { KeyId = KeyId }, SecurityAlgorithms.RsaSha256);
        ValidationKey = new RsaSecurityKey(publicParameters) { KeyId = KeyId };
        PublicJwk = new PublicJsonWebKey("RSA", "sig", SecurityAlgorithms.RsaSha256, KeyId,
            Base64UrlEncoder.Encode(publicParameters.Modulus), Base64UrlEncoder.Encode(publicParameters.Exponent));
    }

    /// <summary>RFC 7638 thumbprint of the public key; emitted as the JWT <c>kid</c> header.</summary>
    public string KeyId { get; }

    /// <summary>RS256 credentials over the private key.</summary>
    public SigningCredentials SigningCredentials { get; }

    /// <summary>Public-only key used by this service to validate its own tokens.</summary>
    public SecurityKey ValidationKey { get; }

    /// <summary>The public key in JWK form (no private members).</summary>
    public PublicJsonWebKey PublicJwk { get; }

    /// <summary>True when this process generated the key file (non-production convenience).</summary>
    public bool Generated { get; }

    /// <summary>Location of the key file (not secret itself).</summary>
    public string KeyPath { get; }

    /// <summary>
    /// Loads the key, or creates it where allowed. Concurrent first starts on a shared volume are safe: the file is
    /// created with <see cref="FileMode.CreateNew"/>, and the loser of the race reads the winner's key.
    /// </summary>
    /// <exception cref="InvalidOperationException">Missing key outside Development/Demo/Testing, or a weak key.</exception>
    public static SigningKeyProvider LoadOrCreate(string path, string environmentName)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException("Jwt:PrivateKeyPath is required.");

        if (!File.Exists(path))
        {
            if (!GenerationAllowedEnvironments.Contains(environmentName, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException(
                    $"JWT signing key not found at Jwt:PrivateKeyPath. Provision it before starting in '{environmentName}'.");

            if (TryCreateKeyFile(path))
                return new SigningKeyProvider(Load(path), generated: true, path);
        }

        return new SigningKeyProvider(Load(path), generated: false, path);
    }

    private static RSA Load(string path)
    {
        var rsa = RSA.Create();
        try
        {
            rsa.ImportFromPem(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException)
        {
            rsa.Dispose();
            // Do not include the file content in the message.
            throw new InvalidOperationException("Jwt:PrivateKeyPath does not contain a valid RSA private key PEM.");
        }

        if (rsa.KeySize < MinimumKeySizeBits)
        {
            rsa.Dispose();
            throw new InvalidOperationException($"JWT signing key must be at least {MinimumKeySizeBits} bits.");
        }
        return rsa;
    }

    /// <summary>Generates a new 2048-bit key and writes it owner-read/write only. Returns false if another process won the race.</summary>
    private static bool TryCreateKeyFile(string path)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            if (OperatingSystem.IsWindows())
                Directory.CreateDirectory(directory);
            else
                Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        using var rsa = RSA.Create(MinimumKeySizeBits);
        var pem = rsa.ExportPkcs8PrivateKeyPem();

        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        try
        {
            using var writer = new StreamWriter(path, options);
            writer.Write(pem);
            return true;
        }
        catch (IOException) when (File.Exists(path))
        {
            return false; // created concurrently by another replica
        }
    }

    /// <inheritdoc />
    public void Dispose() => _rsa.Dispose();
}

/// <summary>Public RSA JWK as published at <c>/.well-known/jwks.json</c> (RFC 7517).</summary>
/// <param name="Kty">Key type (<c>RSA</c>).</param>
/// <param name="Use">Public key use (<c>sig</c>).</param>
/// <param name="Alg">Algorithm (<c>RS256</c>).</param>
/// <param name="Kid">Key id.</param>
/// <param name="N">Modulus, base64url.</param>
/// <param name="E">Exponent, base64url.</param>
public sealed record PublicJsonWebKey(
    [property: System.Text.Json.Serialization.JsonPropertyName("kty")] string Kty,
    [property: System.Text.Json.Serialization.JsonPropertyName("use")] string Use,
    [property: System.Text.Json.Serialization.JsonPropertyName("alg")] string Alg,
    [property: System.Text.Json.Serialization.JsonPropertyName("kid")] string Kid,
    [property: System.Text.Json.Serialization.JsonPropertyName("n")] string N,
    [property: System.Text.Json.Serialization.JsonPropertyName("e")] string E);
