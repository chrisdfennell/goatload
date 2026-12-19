using System.Security.Cryptography;
using System.Text;

namespace Goatload.Core.Private;

public sealed record PinHash(byte[] Salt, byte[] Hash, int Iterations)
{
    private const int PinIterations = 600_000;

    public static bool IsValidPin(string pin) => pin is { Length: >= 4 and <= 8 } && pin.All(c => c is >= '0' and <= '9');

    public static PinHash Create(string pin)
    {
        if (!IsValidPin(pin)) throw new ArgumentException("PIN must be 4 to 8 digits.", nameof(pin));
        var salt = RandomNumberGenerator.GetBytes(16);
        return new PinHash(salt, Derive(pin, salt, PinIterations), PinIterations);
    }

    public bool Verify(string pin) =>
        IsValidPin(pin) && CryptographicOperations.FixedTimeEquals(Derive(pin, Salt, Iterations), Hash);

    private static byte[] Derive(string pin, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, iterations, HashAlgorithmName.SHA256, 32);
}
