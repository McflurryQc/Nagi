using System;
using System.Security.Cryptography;
using System.Text;

namespace Nagi.Core
{
    public enum SecretPurpose { SteamGridDb, GgDeals, IsThereAnyDeal, Vibepollo }

    // Text only the current Windows user can read back (DPAPI), kept as Base64 in settings.json. Each key is sealed for its
    // own purpose, so one key's sealed text never opens as another.
    public static class Secret
    {
        public static string Protect(string text, SecretPurpose purpose = SecretPurpose.SteamGridDb)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sealedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(text), Entropy(purpose), DataProtectionScope.CurrentUser);
            return Convert.ToBase64String(sealedBytes);
        }

        public static string Unprotect(string stored, SecretPurpose purpose = SecretPurpose.SteamGridDb)
        {
            if (string.IsNullOrEmpty(stored)) return null;
            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), Entropy(purpose), DataProtectionScope.CurrentUser));
            }
            catch (Exception e) when (e is CryptographicException || e is FormatException)
            {
                return null;
            }
        }

        public static string LastFour(string key) => string.IsNullOrEmpty(key) ? "" : "…" + (key.Length <= 4 ? key : key.Substring(key.Length - 4));

        private static byte[] Entropy(SecretPurpose purpose)
        {
            switch (purpose)
            {
                case SecretPurpose.GgDeals: return Encoding.UTF8.GetBytes("Nagi GG.deals key");
                case SecretPurpose.IsThereAnyDeal: return Encoding.UTF8.GetBytes("Nagi IsThereAnyDeal key");
                case SecretPurpose.Vibepollo: return Encoding.UTF8.GetBytes("Nagi Vibepollo token");
                default: return Encoding.UTF8.GetBytes("Nagi SteamGridDB key");
            }
        }
    }
}
