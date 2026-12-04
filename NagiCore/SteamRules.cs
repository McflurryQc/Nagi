using System;
using System.Text;
using System.Text.RegularExpressions;

namespace Nagi.Core
{
    // Ported from Keven's Selene fork (SteamRules.cs), see NOTICE.md: the rules Nagi's Steam login lives by, free of
    // Playnite, WPF and the network so they can be tested alone.
    public static class SteamRules
    {
        public const ulong SteamIdBase = 76561197960265728UL;

        public const int Offline = 0, Online = 1, Busy = 2, Away = 3, Snooze = 4, Invisible = 7;

        // -1 sets no status. Never Invisible or Offline: Invisible on a second session takes Steam desktop's friends list
        // offline, and an Online session would show a player who chose to hide.
        public static int ForSession(int chosen)
        {
            switch (chosen)
            {
                case Online:
                case Busy:
                case Away:
                    return chosen;
                case Snooze:
                    return Away;
                default:
                    return -1;
            }
        }

        public static int SavedStatus(string text, out DateTime at)
        {
            at = DateTime.MinValue;
            var parts = (text ?? "").Trim().Split(' ');
            if (parts.Length != 2 || !int.TryParse(parts[0], out var status) || !long.TryParse(parts[1], out var ticks)) return Online;
            if (status != Online && status != Away && status != Invisible && status != Offline) return Online;
            if (ticks <= 0 || ticks > DateTime.MaxValue.Ticks) return Online;
            at = new DateTime(ticks, DateTimeKind.Utc);
            return status;
        }

        public static string SaveStatus(int status, DateTime at) => status + " " + at.ToUniversalTime().Ticks;

        // Steam desktop's localconfig.vdf keeps its last status per account as
        // "FriendStoreLocalPrefs_<account id>"  "{\"ePersonaState\":7,...}"; -1 when there is none.
        public static int DesktopStatus(string vdf, uint accountId)
        {
            if (string.IsNullOrEmpty(vdf)) return -1;
            var match = Regex.Match(vdf, "\"FriendStoreLocalPrefs_" + accountId + "\"[^\\r\\n]*?ePersonaState\\\\?\"\\s*:\\s*(\\d{1,2})");
            return match.Success && int.TryParse(match.Groups[1].Value, out var state) ? state : -1;
        }

        // Steam desktop's file is only a hint (it isn't rewritten on every change), so it can make Nagi hide, never show.
        public static int StatusAtConnect(int picked, DateTime pickedAt, int desktop, DateTime desktopAt)
        {
            if ((desktop == Invisible || desktop == Offline) && desktopAt > pickedAt && ForSession(picked) >= 0) return Invisible;
            return picked;
        }

        private static readonly Regex Jwt = new Regex(@"ey[A-Za-z0-9_\-]{6,}\.[A-Za-z0-9_\-]{6,}\.[A-Za-z0-9_\-]{6,}", RegexOptions.Compiled);
        private static readonly Regex TokenParameter = new Regex(@"\b((?:access|refresh)_token)=[^&\s""']+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static string Redact(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            text = TokenParameter.Replace(text, "$1=[hidden]");
            return Jwt.Replace(text, "[steam token]");
        }

        public static bool LooksLikeToken(string token) =>
            !string.IsNullOrEmpty(token) && token.Length < 4096 && Regex.IsMatch(token, @"^ey[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+\.[A-Za-z0-9_\-]+$");

        public static bool IsSteamId(ulong id) => id > SteamIdBase && id - SteamIdBase < 0x100000000UL;

        public static uint AccountId(ulong steamId) => IsSteamId(steamId) ? (uint)(steamId - SteamIdBase) : 0;

        // Friend lists also hold groups; only people (account type 1) are friends.
        public static bool IsPerson(ulong id) => id != 0 && ((id >> 52) & 0xF) == 1;

        public static bool IsChallengeUrl(string url) =>
            !string.IsNullOrEmpty(url) && url.Length <= 100 && Regex.IsMatch(url, @"^https://s\.team/q/[0-9]+/[0-9]+$");

        public static ulong TokenSteamId(string token)
        {
            var match = Regex.Match(Payload(token), "\"sub\"\\s*:\\s*\"(\\d{17})\"");
            return match.Success && ulong.TryParse(match.Groups[1].Value, out var id) && IsSteamId(id) ? id : 0;
        }

        public static DateTime TokenExpiry(string token)
        {
            var match = Regex.Match(Payload(token), "\"exp\"\\s*:\\s*(\\d{9,11})");
            return match.Success && long.TryParse(match.Groups[1].Value, out var seconds) ? FromUnix(seconds) : DateTime.MinValue;
        }

        private static string Payload(string token)
        {
            var parts = (token ?? "").Split('.');
            if (parts.Length != 3) return "";
            var base64 = parts[1].Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
            try
            {
                return Encoding.UTF8.GetString(Convert.FromBase64String(base64));
            }
            catch (FormatException)
            {
                return "";
            }
        }

        // Logon results after which Steam won't take this login again (device removed, login revoked or expired,
        // account locked). Anything else (busy, try another server, rate limit) is tried again later.
        public static bool LoginRefused(int eresult)
        {
            switch (eresult)
            {
                case 5:
                case 15:
                case 18:
                case 26:
                case 27:
                case 63:
                case 65:
                    return true;
                default:
                    return false;
            }
        }

        // Snooze shows as away; looking to trade or play show as online.
        public static FriendState StateOf(uint personaState)
        {
            switch (personaState)
            {
                case 1:
                case 5:
                case 6:
                    return FriendState.Online;
                case 2:
                    return FriendState.Busy;
                case 3:
                case 4:
                    return FriendState.Away;
                default:
                    return FriendState.Offline;
            }
        }

        // No hash, or one of zeros only, is Steam's default avatar.
        public static string AvatarUrl(string hash)
        {
            if (string.IsNullOrEmpty(hash) || !Regex.IsMatch(hash, "^[0-9a-f]{40}$") || Regex.IsMatch(hash, "^0+$")) return null;
            return "https://avatars.steamstatic.com/" + hash + "_full.jpg";
        }

        public static string HexHash(byte[] bytes)
        {
            if (bytes == null) return null;
            var text = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes) text.Append(b.ToString("x2"));
            return text.ToString();
        }

        public static DateTime FromUnix(long seconds) => new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(seconds);

        public static uint ToUnix(DateTime time) =>
            (uint)Math.Max(0, (time.ToUniversalTime() - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds);

        public const int MaxMessage = 5000;

        private static readonly Regex Emoticon = new Regex(@"\[emoticon\](.*?)\[/emoticon\]", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        private static readonly Regex Sticker = new Regex(@"\[sticker[^\]]*\](.*?\[/sticker\])?", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        private static readonly Regex Picture = new Regex(@"\[img[^\]]*\](.*?\[/img\])?", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        private static readonly Regex Invite = new Regex(@"\[(lobbyinvite|gameinvite|tradeoffer|broadcastinvite)\b[^\]]*\](.*?\[/\1\])?", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        // Only Steam's own codes: "[like this]" written by someone stays.
        private static readonly Regex Tag = new Regex(@"(?<!\\)\[/?(?:b|i|u|s|strike|url|spoiler|quote|code|pre|noparse|h1|h2|h3|list|olist|\*|hr|table|tr|td|th|mention|random|flip|roll)(?:=[^\]]*)?(?: [^\]]*)?\]", RegexOptions.IgnoreCase);

        // A chat message as text: an emoticon as :name:, a sticker, picture or invite as a word in brackets.
        public static string PlainText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            text = Emoticon.Replace(text, m => ":" + m.Groups[1].Value.Trim() + ":");
            text = Sticker.Replace(text, "(sticker)");
            text = Picture.Replace(text, "(picture)");
            text = Invite.Replace(text, "(invite)");
            text = Tag.Replace(text, "");
            return text.Replace("\\[", "[").Replace("\\]", "]").Trim();
        }

        public static string Preview(string text, int max)
        {
            var line = Regex.Replace(PlainText(text), @"\s+", " ").Trim();
            return line.Length <= max ? line : line.Substring(0, Math.Max(1, max - 1)).TrimEnd() + "…";
        }

        public static bool Sendable(string text) => text != null && text.Trim().Length > 0 && text.Length <= MaxMessage;
    }

    public enum FriendState { Offline, Online, Away, Busy }
}
