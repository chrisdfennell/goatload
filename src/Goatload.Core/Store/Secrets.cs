using System.Security.Cryptography;
using System.Text;

namespace Goatload.Core.Store;

/// <summary>DPAPI, current user; the purpose string is the entropy so blobs can't be swapped between uses.</summary>
public static class Secrets
{
    public static byte[] Protect(byte[] plain, string purpose) =>
        ProtectedData.Protect(plain, Encoding.UTF8.GetBytes(purpose), DataProtectionScope.CurrentUser);

    public static byte[] Unprotect(byte[] @sealed, string purpose) =>
        ProtectedData.Unprotect(@sealed, Encoding.UTF8.GetBytes(purpose), DataProtectionScope.CurrentUser);
}
