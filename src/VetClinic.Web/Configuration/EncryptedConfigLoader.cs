using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VetClinic.Web.Configuration;

public static class EncryptedConfigLoader
{
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;
    private const int Iterations = 200_000;
    public const string EncryptedFileName = "appsettings.enc";

    private sealed class EncryptedEnvelope
    {
        public string Alg { get; set; } = "AES-256-GCM";
        public string Kdf { get; set; } = "PBKDF2-SHA256";
        public int Iter { get; set; } = Iterations;
        public string Salt { get; set; } = string.Empty;
        public string Nonce { get; set; } = string.Empty;
        public string Tag { get; set; } = string.Empty;
        public string Data { get; set; } = string.Empty;
    }

    public static void EncryptFile(string inputJsonPath, string outputEncPath, string passphrase)
    {
        if (string.IsNullOrWhiteSpace(passphrase) || passphrase.Length < 8)
            throw new ArgumentException("La clave maestra debe tener al menos 8 caracteres.");

        if (!File.Exists(inputJsonPath))
            throw new FileNotFoundException($"No se encontró el archivo fuente: {inputJsonPath}");

        var plaintext = File.ReadAllBytes(inputJsonPath);
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var ciphertext = new byte[plaintext.Length];

        var key = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(passphrase),
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            KeySize);

        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Encrypt(nonce, plaintext, ciphertext, tag);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plaintext);
        }

        var envelope = new EncryptedEnvelope
        {
            Salt = Convert.ToBase64String(salt),
            Nonce = Convert.ToBase64String(nonce),
            Tag = Convert.ToBase64String(tag),
            Data = Convert.ToBase64String(ciphertext)
        };

        var json = JsonSerializer.Serialize(envelope, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(outputEncPath, json, Encoding.UTF8);
    }

    public static void LoadIntoConfiguration(IConfigurationBuilder config, string contentRootPath, string passphrase)
    {
        if (string.IsNullOrWhiteSpace(passphrase))
            throw new InvalidOperationException("La variable VETCLINIC_SECRET_KEY está vacía.");

        var encPath = ResolveEncryptedPath(contentRootPath)
            ?? throw new FileNotFoundException($"No se encontró {EncryptedFileName} en el proyecto.");

        var raw = File.ReadAllText(encPath, Encoding.UTF8);
        var env = JsonSerializer.Deserialize<EncryptedEnvelope>(raw)
            ?? throw new InvalidDataException($"El archivo {EncryptedFileName} tiene un formato inválido.");

        var salt = Convert.FromBase64String(env.Salt);
        var nonce = Convert.FromBase64String(env.Nonce);
        var tag = Convert.FromBase64String(env.Tag);
        var ciphertext = Convert.FromBase64String(env.Data);
        var iter = env.Iter > 0 ? env.Iter : Iterations;

        var key = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(passphrase),
            salt,
            iter,
            HashAlgorithmName.SHA256,
            KeySize);

        var plaintext = new byte[ciphertext.Length];
        try
        {
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(nonce, ciphertext, tag, plaintext);
        }
        catch (AuthenticationTagMismatchException)
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw new UnauthorizedAccessException("Clave VETCLINIC_SECRET_KEY incorrecta para descifrar appsettings.enc.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        config.AddJsonStream(new MemoryStream(plaintext, writable: false));
    }

    public static string? ResolveEncryptedPath(string contentRootPath)
    {
        var candidates = new[]
        {
            Path.Combine(contentRootPath, EncryptedFileName),
            Path.Combine(AppContext.BaseDirectory, EncryptedFileName)
        };
        return candidates.FirstOrDefault(File.Exists);
    }
}
