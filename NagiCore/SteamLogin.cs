using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace Nagi.Core
{
    // Ported from Keven's Selene fork (SteamLogin.cs), see NOTICE.md. One profile's Steam login: account name,
    // SteamID64 and refresh token sealed for this Windows user in its own file, never in settings or the log. The access
    // token stays in memory.
    public sealed class SteamLogin
    {
        public const string FileName = "steam-login.dat";
        private const string Header = "nagi-steam-login 1";
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("Nagi Steam login");

        private readonly object gate = new object();
        private readonly string path;
        private string account;
        private string refresh;
        private string access;
        private ulong steamId;

        public SteamLogin(string path)
        {
            this.path = path;
            Load();
        }

        // Raised on whatever thread made the change.
        public event Action Changed;

        public string FilePath => path;

        public bool SignedIn { get { lock (gate) return refresh != null; } }
        public string AccountName { get { lock (gate) return account; } }
        public ulong SteamId { get { lock (gate) return steamId; } }
        public string RefreshToken { get { lock (gate) return refresh; } }

        public string AccessToken
        {
            get { lock (gate) return access; }
            set { lock (gate) access = SteamRules.LooksLikeToken(value) ? value : null; }
        }

        private void Load()
        {
            try
            {
                if (path == null || !File.Exists(path)) return;
                var text = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser));
                var lines = text.Split('\n');
                if (lines.Length == 4 && lines[0] == Header && ulong.TryParse(lines[2], out var id) && SteamRules.IsSteamId(id)
                    && lines[1].Length > 0 && SteamRules.LooksLikeToken(lines[3]))
                {
                    account = lines[1];
                    steamId = id;
                    refresh = lines[3];
                }
                else NagiLog.Info("Steam: the saved login is not in a form Nagi knows; ignored");
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is CryptographicException)
            {
                NagiLog.Info("Steam: the saved login could not be read (" + e.GetType().Name + ")");
            }
        }

        public bool Save(string accountName, ulong id, string refreshToken, string accessToken)
        {
            if (string.IsNullOrEmpty(accountName) || accountName.IndexOf('\n') >= 0 || !SteamRules.IsSteamId(id) || !SteamRules.LooksLikeToken(refreshToken))
            {
                NagiLog.Info("Steam: Steam's answer was missing a part; nothing saved");
                return false;
            }

            try
            {
                var bytes = Encoding.UTF8.GetBytes(Header + "\n" + accountName + "\n" + id + "\n" + refreshToken);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var temp = path + ".new";
                File.WriteAllBytes(temp, ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is CryptographicException)
            {
                NagiLog.Info("Steam: the login could not be saved (" + e.GetType().Name + ")");
                return false;
            }

            lock (gate)
            {
                account = accountName;
                steamId = id;
                refresh = refreshToken;
                access = SteamRules.LooksLikeToken(accessToken) ? accessToken : null;
            }

            NagiLog.Info("Steam: login saved");
            Raise();
            return true;
        }

        public void Forget(string why)
        {
            bool had;
            lock (gate)
            {
                had = refresh != null;
                account = null;
                refresh = null;
                access = null;
                steamId = 0;
            }

            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Info("Steam: the saved login could not be deleted (" + e.GetType().Name + ")");
            }

            NagiLog.Info("Steam: signed out: " + why);
            if (had) Raise();
        }

        private void Raise()
        {
            try
            {
                Changed?.Invoke();
            }
            catch (Exception e)
            {
                NagiLog.Error("Steam: a login listener failed", new Exception(SteamRules.Redact(e.Message)));
            }
        }
    }

    // Ported from Keven's Selene fork (SteamLogin.cs), see NOTICE.md. One QR sign-in with Steam's authentication web
    // service as a Steam client login (platform type 1), the only kind the live connection accepts. Steam replaces the
    // code about every 20 s while nobody scans it. Changed fires on the thread that made the sign-in.
    public sealed class SteamSignIn
    {
        public enum States { Starting, Waiting, Scanned, Approved, Ended, Unreachable, Cancelled }

        private const string Service = "https://api.steampowered.com/IAuthenticationService/";

        // The name Steam shows for this login under Authorized devices.
        public const string DeviceName = "Nagi for Playnite";

        private readonly SteamLogin login;
        private readonly Dispatcher dispatcher;
        private volatile bool cancelled;
        private string clientId;
        private string requestId;
        private int interval = 5;

        public SteamSignIn(SteamLogin login)
        {
            this.login = login;
            dispatcher = Dispatcher.FromThread(Thread.CurrentThread);
            State = States.Starting;
        }

        public States State { get; private set; }

        public string ChallengeUrl { get; private set; }

        public event Action<SteamSignIn> Changed;

        public void Start() => new Thread(Run) { IsBackground = true, Name = "Nagi Steam sign-in" }.Start();

        // Steam lets an unused code expire on its own.
        public void Cancel()
        {
            if (cancelled) return;
            cancelled = true;
            Set(States.Cancelled, null);
        }

        private void Run()
        {
            try
            {
                var begin = Call("BeginAuthSessionViaQR", "device_friendly_name=" + Uri.EscapeDataString(DeviceName) + "&platform_type=1&website_id=Community");
                if (begin == null) return;
                clientId = Text(begin, "client_id");
                requestId = Text(begin, "request_id");
                var url = Text(begin, "challenge_url");
                if (int.TryParse(Text(begin, "interval"), out var every) && every >= 1 && every <= 30) interval = every;
                if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(requestId) || !SteamRules.IsChallengeUrl(url))
                {
                    NagiLog.Info("Steam sign-in: Steam's answer had no usable code");
                    Set(States.Unreachable, null);
                    return;
                }

                NagiLog.Info("Steam sign-in: code shown, asking every " + interval + " s");
                Set(States.Waiting, url);
                var giveUp = DateTime.UtcNow.AddMinutes(10);
                while (!cancelled)
                {
                    Thread.Sleep(interval * 1000);
                    if (cancelled) return;
                    if (DateTime.UtcNow > giveUp)
                    {
                        NagiLog.Info("Steam sign-in: nobody approved it in 10 minutes");
                        Set(States.Ended, null);
                        return;
                    }

                    var poll = Call("PollAuthSessionStatus", "client_id=" + Uri.EscapeDataString(clientId) + "&request_id=" + Uri.EscapeDataString(requestId));
                    if (poll == null || cancelled) return;
                    var newClient = Text(poll, "new_client_id");
                    if (!string.IsNullOrEmpty(newClient)) clientId = newClient;
                    var newUrl = Text(poll, "new_challenge_url");
                    if (SteamRules.IsChallengeUrl(newUrl))
                    {
                        NagiLog.Info("Steam sign-in: Steam replaced the code");
                        Set(State, newUrl);
                    }

                    var refreshToken = Text(poll, "refresh_token");
                    if (!string.IsNullOrEmpty(refreshToken))
                    {
                        var saved = login.Save(Text(poll, "account_name"), SteamRules.TokenSteamId(refreshToken), refreshToken, Text(poll, "access_token"));
                        NagiLog.Info("Steam sign-in: " + (saved ? "approved" : "approved, but the login could not be kept"));
                        Set(saved ? States.Approved : States.Unreachable, null);
                        return;
                    }

                    if (State == States.Waiting && Text(poll, "had_remote_interaction") == "True")
                    {
                        NagiLog.Info("Steam sign-in: scanned, waiting for approval");
                        Set(States.Scanned, null);
                    }
                }
            }
            catch (Exception e)
            {
                NagiLog.Info("Steam sign-in: failed (" + e.GetType().Name + ")");
                Set(States.Unreachable, null);
            }
        }

        private Dictionary<string, object> Call(string method, string form)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(Service + method + "/v1/");
            request.Method = "POST";
            request.ContentType = "application/x-www-form-urlencoded";
            request.UserAgent = "Nagi";
            request.Timeout = 15000;
            var bytes = Encoding.UTF8.GetBytes(form);
            try
            {
                using (var stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                {
                    var eresult = response.Headers["x-eresult"];
                    var text = reader.ReadToEnd();
                    if (!string.IsNullOrEmpty(eresult) && eresult != "1")
                    {
                        // 9, 27 or 42: the session is over: denied, expired or approved elsewhere.
                        NagiLog.Info("Steam sign-in: " + method + " ended by Steam (result " + eresult + ")");
                        if (!cancelled) Set(States.Ended, null);
                        return null;
                    }

                    var root = new JavaScriptSerializer().DeserializeObject(text) as Dictionary<string, object>;
                    var body = root != null && root.TryGetValue("response", out var inner) ? inner as Dictionary<string, object> : null;
                    if (body == null)
                    {
                        NagiLog.Info("Steam sign-in: " + method + " answered without a response");
                        if (!cancelled) Set(States.Unreachable, null);
                    }

                    return body;
                }
            }
            catch (WebException e)
            {
                var http = e.Response as HttpWebResponse;
                NagiLog.Info("Steam sign-in: " + method + " failed (" + (http != null ? "HTTP " + (int)http.StatusCode : e.Status.ToString()) + ")");
                if (!cancelled) Set(States.Unreachable, null);
                return null;
            }
        }

        private static string Text(Dictionary<string, object> answer, string key) =>
            answer != null && answer.TryGetValue(key, out var value) && value != null ? Convert.ToString(value, CultureInfo.InvariantCulture) : null;

        private void Set(States state, string url)
        {
            Action apply = () =>
            {
                if (State == States.Cancelled && state != States.Cancelled) return;
                State = state;
                if (url != null) ChallengeUrl = url;
                else if (state != States.Waiting && state != States.Scanned) ChallengeUrl = null;
                Changed?.Invoke(this);
            };
            if (dispatcher != null) dispatcher.BeginInvoke(apply);
            else lock (this) apply();
        }
    }
}
