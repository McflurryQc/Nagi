using System;
using System.Security.Cryptography;
using System.Text;

namespace Nagi.Core
{
    // Text only the current Windows user can read back (DPAPI), kept as Base64 in settings.json.
    public static class Secret
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Nagi SteamGridDB key");

        public static string Protect(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sealedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(text), Entropy, DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(sealedBytes);
        }

        public static string Unprotect(string stored)
        {
            if (string.IsNullOrEmpty(stored)) return null;
            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), Entropy, DataProtectionScope.CurrentUser));
            }
            catch (Exception e) when (e is CryptographicException || e is FormatException)
            {
                return null;
            }
        }
    }
}
