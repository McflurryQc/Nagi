using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Nagi.Core
{
    public enum SteamState { Off, Connecting, Online, Reconnecting }

    // Nagi's own live connection to Steam for the signed-in profile's login; the protocol details follow Keven's Selene
    // fork (see NOTICE.md). Open while signed in, with no game running and Playnite not closing (Nagi Core only runs in
    // fullscreen with Nagi active). Leaving only closes the socket: Steam's log-off message revokes a client login, so
    // it is sent by Sign out alone. It never sets Invisible or Offline (SteamRules.ForSession).
    public sealed class SteamConnection : ISteamChatLink, IStoreWishlistLink
    {
        private const uint ClientHeartBeat = 703, ClientLogOff = 706, ClientChangeStatus = 716, ClientLogOnResponse = 751,
            ClientLoggedOff = 757, ClientLogon = 5514, ClientHello = 9805, ServiceMethod = 146;

        private const int ProtocolVersion = 65580;

        // Keeps Nagi's session apart from Steam desktop's on the same account.
        private const uint LoginId = 0x4E414749;

        private const string Refused = "refused";
        private const string ServersHeader = "nagi-steam-servers 1";

        private readonly Dispatcher ui;
        private readonly string serversFile;
        private readonly object gate = new object();
        private readonly SemaphoreSlim renewGate = new SemaphoreSlim(1, 1);
        private SteamLogin login;
        private string statusFile;
        private bool started;
        private bool stopping;
        private bool playing;
        private bool reconnectNow;
        private CancellationTokenSource runStop;
        private SteamLogin runLogin;
        private Task running;
        private TaskCompletionSource<bool> wake = new TaskCompletionSource<bool>();
        private DateTime lastNetworkWake = DateTime.MinValue;
        private SteamSocket live;
        private Task logOffSending = Task.FromResult(true);
        private int serverTurn;
        private int changePending;
        private DateTime lastChanged;
        private int picked = SteamRules.Online;
        private DateTime pickedAt = DateTime.MinValue;
        private uint cellId;

        public SteamConnection(Dispatcher ui, string dataFolder)
        {
            this.ui = ui;
            serversFile = Path.Combine(dataFolder, "steam-servers.txt");
        }

        public SteamState State { get; private set; }

        public bool IsOnline => State == SteamState.Online;

        // Nagi closes its Steam connection while a game runs. Until it is back and friends' states have had a few
        // seconds to arrive, what Steam showed before the game is still the best answer. Gives up 30 s after the game.
        private long settleUntil;
        private static readonly TimeSpan AfterGame = TimeSpan.FromSeconds(30), AfterLogon = TimeSpan.FromSeconds(5);
        public bool Settling => SignedIn && (playing || SettleLeft > TimeSpan.Zero);
        // Zero while a game runs: its end raises Changed.
        public TimeSpan SettleLeft => playing ? TimeSpan.Zero
            : TimeSpan.FromTicks(Math.Max(0, Interlocked.Read(ref settleUntil) - DateTime.UtcNow.Ticks));
        internal bool ActiveAccountOnline
        {
            get
            {
                var account = login;
                return IsOnline && account?.SignedIn == true && runLogin == account && live?.SteamId == account.SteamId;
            }
        }

        public SteamLogin Login => login;

        public bool SignedIn => login != null && login.SignedIn;

        public ulong SteamId => live?.SteamId ?? login?.SteamId ?? 0;

        public int ChosenStatus { get; private set; } = SteamRules.Online;

        // The state, the friends or the profiles changed: on the UI thread, at most about once a second.
        public event Action Changed;

        // Signed in or out, or another profile's login: on the UI thread.
        public event Action LoginChanged;

        // Pushes that aren't answers to a call, on the socket's thread.
        public event Action<SteamPacket> Received;

        public event Action<string, SteamProto> Notified;

        public event Action LoggedOn;

        // Steam sends friends' states only once the session has a status.
        public event Action StatusSet;

        public void UseLogin(SteamLogin profileLogin, string profileStatusFile)
        {
            if (login != null) login.Changed -= OnLoginChanged;
            login = profileLogin;
            statusFile = profileStatusFile;
            if (login != null) login.Changed += OnLoginChanged;
            LoadStatus();
            OnUi(() => LoginChanged?.Invoke());
            Reconsider("the profile changed");
        }

        public void Start()
        {
            if (started) return;
            started = true;
            NetworkChange.NetworkAvailabilityChanged += (s, e) =>
            {
                if (e.IsAvailable)
                {
                    NagiLog.Info("Steam: the network is back");
                    Wake();
                    return;
                }

                var socket = live;
                if (socket == null) return;
                NagiLog.Info("Steam: the network went away");
                Background(socket.CloseAsync(), "close");
            };
            NetworkChange.NetworkAddressChanged += (s, e) =>
            {
                if (State != SteamState.Reconnecting) return;
                lock (gate)
                {
                    if ((DateTime.UtcNow - lastNetworkWake).TotalSeconds < 5) return;
                    lastNetworkWake = DateTime.UtcNow;
                }

                Wake();
            };
            Reconsider("Nagi started");
        }

        public void GameStarted()
        {
            playing = true;
            Reconsider("a game started");
        }

        public void GameStopped()
        {
            Interlocked.Exchange(ref settleUntil, (DateTime.UtcNow + AfterGame).Ticks);
            playing = false;
            Reconsider("the game ended");
        }

        public void Stop()
        {
            stopping = true;
            Reconsider("Playnite is closing");
            var run = running;
            if (run == null) return;
            try
            {
                run.Wait(3000);
            }
            catch (AggregateException)
            {
            }
        }

        private bool Wanted => started && !stopping && !playing && SignedIn;

        private void OnLoginChanged()
        {
            OnUi(() => LoginChanged?.Invoke());
            Reconsider("the login changed");
        }

        private void Reconsider(string why)
        {
            lock (gate)
            {
                var want = Wanted;
                var idle = running == null || running.IsCompleted;
                if (want && idle)
                {
                    runStop = new CancellationTokenSource();
                    runLogin = login;
                    var token = runStop.Token;
                    var forLogin = login;
                    NagiLog.Info("Steam: connecting (" + why + ")");
                    running = Task.Run(() => RunAsync(forLogin, token));
                }
                else if ((!want || runLogin != login) && runStop != null && !runStop.IsCancellationRequested)
                {
                    NagiLog.Info("Steam: closing (" + why + ")");
                    runStop.Cancel();
                }
            }
        }

        private void Wake()
        {
            lock (gate)
            {
                reconnectNow = true;
                wake.TrySetResult(true);
            }
        }

        private async Task RunAsync(SteamLogin runFor, CancellationToken token)
        {
            var delay = 5;
            while (!token.IsCancellationRequested)
            {
                var began = DateTime.UtcNow;
                string end;
                try
                {
                    end = await SessionAsync(runFor, token).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    end = "failed (" + e.GetType().Name + ": " + SteamRules.Redact(e.Message) + ")";
                }

                if (token.IsCancellationRequested || end == Refused) break;
                if ((DateTime.UtcNow - began).TotalMinutes >= 2) delay = 5;
                SetState(SteamState.Reconnecting);
                TaskCompletionSource<bool> woken;
                bool now;
                lock (gate)
                {
                    now = reconnectNow;
                    reconnectNow = false;
                    woken = wake = new TaskCompletionSource<bool>();
                }

                NagiLog.Info("Steam: " + end + "; " + (now ? "connecting again now" : "again in " + delay + " s"));
                if (now) continue;
                await Task.WhenAny(Task.Delay(delay * 1000, token), woken.Task).ConfigureAwait(false);
                delay = Math.Min(delay * 2, 300);
            }

            SetState(SteamState.Off);
            NagiLog.Info("Steam: closed" + (runFor.SignedIn ? " (the login stays valid)" : ""));
            await Task.Delay(200).ConfigureAwait(false);
            Reconsider("still wanted");
        }

        private async Task<string> SessionAsync(SteamLogin runFor, CancellationToken token)
        {
            var account = runFor.AccountName;
            var refresh = runFor.RefreshToken;
            if (refresh == null) return "signed out";
            SetState(SteamState.Connecting);
            var servers = Servers();
            if (servers.Count == 0) return "no Steam server list";
            var at = serverTurn++ % servers.Count;
            var socket = new SteamSocket();
            var logOn = new TaskCompletionSource<SteamPacket>();
            var loggedOff = new TaskCompletionSource<int>();
            socket.OnPacket = packet =>
            {
                if (packet.EMsg == ClientLogOnResponse) logOn.TrySetResult(packet);
                else if (packet.EMsg == ClientLoggedOff) loggedOff.TrySetResult(Proto(packet).I32(1, 2));
                else Hand(packet);
            };
            var stopped = new TaskCompletionSource<bool>();
            using (token.Register(() => stopped.TrySetResult(true)))
            {
                try
                {
                    await socket.ConnectAsync(servers[at], 10000, token).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    return token.IsCancellationRequested ? "stopped" : "could not reach Steam server " + (at + 1) + " of " + servers.Count + " (" + e.GetType().Name + ")";
                }

                var receiving = socket.ReceiveLoopAsync();
                await socket.SendAsync(new SteamPacket { EMsg = ClientHello, Body = new SteamProtoWriter().Varint(1, ProtocolVersion).ToArray() }).ConfigureAwait(false);
                await socket.SendAsync(new SteamPacket { EMsg = ClientLogon, SteamId = SteamRules.SteamIdBase, Body = LogonBody(account, refresh) }).ConfigureAwait(false);
                var first = await Task.WhenAny(logOn.Task, receiving, Task.Delay(20000), stopped.Task).ConfigureAwait(false);
                if (first != logOn.Task)
                {
                    await socket.CloseAsync().ConfigureAwait(false);
                    return first == stopped.Task ? "stopped" : first == receiving ? "no logon answer (" + receiving.Result + ")" : "no logon answer in 20 s";
                }

                var answer = logOn.Task.Result;
                var response = Proto(answer);
                var result = response.I32(1, 2);
                if (result != 1)
                {
                    await socket.CloseAsync().ConfigureAwait(false);
                    if (!SteamRules.LoginRefused(result)) return "Steam answered the logon with result " + result;
                    RejectLogin(runFor, "logon answered " + result);
                    return Refused;
                }

                socket.SteamId = answer.SteamId;
                socket.SessionId = answer.SessionId;
                var heartbeat = Math.Max(5, Math.Min(60, response.I32(3, 9)));
                KeepCell(response.U32(7));
                lock (gate) live = socket;
                NagiLog.Info("Steam: logged on (server " + (at + 1) + " of " + servers.Count + ", heartbeat every " + heartbeat + " s)");
                StatusForConnect(socket.SteamId);
                SetState(SteamState.Online);
                Raise(LoggedOn, "logon");
                Background(ApplyStatusAsync(socket), "status");
                Background(RenewAsync(TimeSpan.FromHours(1), null), "token renewal");

                string end = null;
                var nextRenewal = DateTime.UtcNow.AddMinutes(10);
                while (end == null)
                {
                    var tick = Task.Delay(heartbeat * 1000);
                    var woke = await Task.WhenAny(tick, receiving, stopped.Task, loggedOff.Task).ConfigureAwait(false);
                    if (woke == stopped.Task) end = "stopped";
                    else if (woke == receiving) end = "disconnected (" + receiving.Result + ")";
                    else if (woke == loggedOff.Task)
                    {
                        var why = loggedOff.Task.Result;
                        if (SteamRules.LoginRefused(why))
                        {
                            RejectLogin(runFor, "logged off with result " + why);
                            end = Refused;
                        }
                        else end = "Steam ended the session (result " + why + ")";
                    }
                    else
                    {
                        try
                        {
                            await socket.SendAsync(new SteamPacket { EMsg = ClientHeartBeat }, 15000).ConfigureAwait(false);
                        }
                        catch (Exception)
                        {
                            end = "the heartbeat could not be sent";
                            break;
                        }

                        if (DateTime.UtcNow <= nextRenewal) continue;
                        nextRenewal = DateTime.UtcNow.AddMinutes(10);
                        Background(RenewAsync(TimeSpan.FromHours(1), null), "token renewal");
                    }
                }

                lock (gate)
                {
                    if (live == socket) live = null;
                }

                if (end == "stopped") await Task.WhenAny(logOffSending, Task.Delay(5000)).ConfigureAwait(false);
                await socket.CloseAsync().ConfigureAwait(false);
                return end;
            }
        }

        private static byte[] LogonBody(string account, string refresh) =>
            new SteamProtoWriter()
                .Varint(1, ProtocolVersion)
                .Varint(5, 1771)
                .String(6, "english")
                .Varint(7, 20)
                .Bool(8, true)
                .Bytes(11, new SteamProtoWriter().Fixed32(1, LoginId).ToArray())
                .Varint(33, 2)
                .String(50, account)
                .String(95, "Nagi")
                .Bool(101, true)
                .String(108, refresh)
                .ToArray();

        private static SteamProto Proto(SteamPacket packet)
        {
            try
            {
                return SteamProto.Parse(packet.Body);
            }
            catch (InvalidDataException)
            {
                return SteamProto.Parse(new byte[0]);
            }
        }

        private void Hand(SteamPacket packet)
        {
            try
            {
                if (packet.EMsg == ServiceMethod && packet.JobName != null) Notified?.Invoke(packet.JobName, Proto(packet));
                Received?.Invoke(packet);
            }
            catch (Exception e)
            {
                NagiLog.Info("Steam: a listener failed on message " + packet.EMsg + " (" + e.GetType().Name + ")");
            }
        }

        private void RejectLogin(SteamLogin rejected, string what)
        {
            NagiLog.Info("Steam: Steam refused the saved login (" + what + ")");
            OnUi(() => rejected.Forget("Steam refused the saved login"));
        }

        private void LoadStatus()
        {
            picked = SteamRules.Online;
            pickedAt = DateTime.MinValue;
            try
            {
                if (statusFile != null && File.Exists(statusFile)) picked = SteamRules.SavedStatus(File.ReadAllText(statusFile), out pickedAt);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Info("Steam: the saved status could not be read (" + e.GetType().Name + ")");
            }

            ChosenStatus = picked;
        }

        // At connect: the status picked in Nagi, unless Steam desktop saved Invisible or Offline after it.
        private void StatusForConnect(ulong steamId)
        {
            var desktopAt = DateTime.MinValue;
            var desktop = -1;
            try
            {
                var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
                var account = SteamRules.AccountId(steamId);
                var file = steam != null && account != 0 ? Path.Combine(steam.Replace('/', '\\'), "userdata", account.ToString(), "config", "localconfig.vdf") : null;
                if (file != null && File.Exists(file))
                {
                    desktopAt = File.GetLastWriteTimeUtc(file);
                    desktop = SteamRules.DesktopStatus(File.ReadAllText(file), account);
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException)
            {
                NagiLog.Info("Steam: Steam desktop's saved status could not be read (" + e.GetType().Name + ")");
            }

            var now = SteamRules.StatusAtConnect(picked, pickedAt, desktop, desktopAt);
            if (now != picked) NagiLog.Info("Steam: Steam desktop hid after the last status picked in Nagi; Nagi hides too");
            ChosenStatus = now;
        }

        public void SetStatus(int chosen)
        {
            var wasShown = SteamRules.ForSession(ChosenStatus) >= 0;
            picked = chosen;
            pickedAt = DateTime.UtcNow;
            try
            {
                if (statusFile != null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(statusFile));
                    File.WriteAllText(statusFile, SteamRules.SaveStatus(picked, pickedAt));
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Info("Steam: the status could not be saved (" + e.GetType().Name + ")");
            }

            ChosenStatus = chosen;
            RaiseChanged();
            var socket = live;
            if (socket == null) return;
            if (SteamRules.ForSession(chosen) >= 0) Background(ApplyStatusAsync(socket), "status");
            else if (wasShown)
            {
                // A status can't be taken back from a session, so a hiding player gets a new session without one.
                NagiLog.Info("Steam: hiding; the session starts over with no status");
                Wake();
                Background(socket.CloseAsync(), "close");
            }
        }

        private async Task ApplyStatusAsync(SteamSocket socket)
        {
            var status = SteamRules.ForSession(ChosenStatus);
            if (status < 0)
            {
                NagiLog.Info("Steam: no status for this session (the player hides)");
                return;
            }

            await socket.SendAsync(new SteamPacket { EMsg = ClientChangeStatus, Body = new SteamProtoWriter().Varint(1, (ulong)status).ToArray() }).ConfigureAwait(false);
            NagiLog.Info("Steam: session status " + status);
            Raise(StatusSet, "status");
        }

        private static void Raise(Action handler, string what)
        {
            try
            {
                handler?.Invoke();
            }
            catch (Exception e)
            {
                NagiLog.Info("Steam: a " + what + " listener failed (" + e.GetType().Name + ")");
            }
        }

        public async Task<bool> SendAsync(uint emsg, byte[] body)
        {
            var socket = live;
            if (socket == null) return false;
            try
            {
                await socket.SendAsync(new SteamPacket { EMsg = emsg, Body = body }).ConfigureAwait(false);
                return true;
            }
            catch (Exception e)
            {
                NagiLog.Info("Steam: message " + emsg + " could not be sent (" + e.GetType().Name + ")");
                return false;
            }
        }

        // A service method call over the live session; null when there is none, it fails or Steam doesn't answer in time.
        public async Task<SteamPacket> CallAsync(string method, byte[] body, int timeoutMs)
        {
            var socket = live;
            if (socket == null) return null;
            try
            {
                return await socket.CallAsync(method, body, timeoutMs).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                NagiLog.Info("Steam: " + method + " failed (" + e.GetType().Name + ")");
                return null;
            }
        }

        public async Task<bool> NotifyAsync(string method, byte[] body)
        {
            var socket = live;
            if (socket == null) return false;
            try
            {
                await socket.NotifyAsync(method, body).ConfigureAwait(false);
                return true;
            }
            catch (Exception e)
            {
                NagiLog.Info("Steam: " + method + " could not be sent (" + e.GetType().Name + ")");
                return false;
            }
        }

        // A current access token for the web API, renewed over the connection when missing, close to its end, or refused.
        public Task<string> AccessTokenAsync(string refused = null) => RenewAsync(TimeSpan.FromMinutes(2), refused);

        private async Task<string> RenewAsync(TimeSpan margin, string refused)
        {
            await renewGate.WaitAsync().ConfigureAwait(false);
            try
            {
                var current = login;
                if (current == null) return null;
                var token = current.AccessToken;
                if (token != null && token != refused && SteamRules.TokenExpiry(token) > DateTime.UtcNow + margin) return token;
                var socket = live;
                if (socket == null) return token != null && token != refused && SteamRules.TokenExpiry(token) > DateTime.UtcNow ? token : null;
                var refresh = current.RefreshToken;
                if (refresh == null) return null;
                var body = new SteamProtoWriter().String(1, refresh).Fixed64(2, socket.SteamId).Int(3, 0).ToArray();
                SteamPacket answer;
                try
                {
                    answer = await socket.CallAsync("Authentication.GenerateAccessTokenForApp#1", body, 15000).ConfigureAwait(false);
                }
                catch (Exception e)
                {
                    NagiLog.Info("Steam: the access token could not be renewed (" + e.GetType().Name + ")");
                    return null;
                }

                var proto = Proto(answer);
                var access = proto.Str(1);
                var newRefresh = proto.Str(2);
                if (answer.EResult != 1 || !SteamRules.LooksLikeToken(access))
                {
                    NagiLog.Info("Steam: Steam did not renew the access token (result " + answer.EResult + ")");
                    return null;
                }

                if (SteamRules.LooksLikeToken(newRefresh) && newRefresh != refresh) current.Save(current.AccountName, socket.SteamId, newRefresh, access);
                else current.AccessToken = access;
                NagiLog.Info("Steam: access token renewed" + (refused != null ? " after the web API refused it" : "") + ", good for "
                    + Math.Round((SteamRules.TokenExpiry(access) - DateTime.UtcNow).TotalHours, 1) + " h");
                return access;
            }
            finally
            {
                renewGate.Release();
            }
        }

        // A web API GET; a refused token (401) is renewed and the call made once more. Null when it can't be had; a
        // rate limit (429) or other failure is reported through status.
        public async Task<SteamWebAnswer> WebGetAsync(Func<string, string> urlFor, string what)
        {
            var token = await AccessTokenAsync().ConfigureAwait(false);
            if (token == null) return SteamWebAnswer.Failed(0);
            var first = await DownloadAsync(urlFor(token), what).ConfigureAwait(false);
            if (first.Status != 401) return first;
            token = await AccessTokenAsync(token).ConfigureAwait(false);
            if (token == null) return SteamWebAnswer.Failed(401);
            return await DownloadAsync(urlFor(token), what).ConfigureAwait(false);
        }

        // A web API POST, the token in the form body only (never in the address), retried once with a renewed token.
        public async Task<SteamWebAnswer> WebPostAsync(string url, IDictionary<string, string> fields, string what)
        {
            var token = await AccessTokenAsync().ConfigureAwait(false);
            if (token == null) return SteamWebAnswer.Failed(0);
            var first = await DownloadAsync(url, what, PostForm(token, fields)).ConfigureAwait(false);
            if (first.Status != 401) return first;
            token = await AccessTokenAsync(token).ConfigureAwait(false);
            if (token == null) return SteamWebAnswer.Failed(401);
            return await DownloadAsync(url, what, PostForm(token, fields)).ConfigureAwait(false);
        }

        public static string PostForm(string token, IDictionary<string, string> fields) =>
            string.Join("&", new[] { "access_token=" + Uri.EscapeDataString(token) }
                .Concat(fields.Select(f => Uri.EscapeDataString(f.Key) + "=" + Uri.EscapeDataString(f.Value ?? ""))));

        private static async Task<SteamWebAnswer> DownloadAsync(string url, string what, string form = null)
        {
            try
            {
                var answer = await Task.Run(() => Download(url, form)).ConfigureAwait(false);
                return SteamWebAnswer.Ok(answer.Key, answer.Value);
            }
            catch (WebException e)
            {
                var status = e.Response is HttpWebResponse http ? (int)http.StatusCode : -1;
                if (status != 401) NagiLog.Info("Steam web: " + what + " failed (" + (status > 0 ? "HTTP " + status : e.Status.ToString()) + ")");
                return SteamWebAnswer.Failed(status);
            }
            catch (Exception e) when (e is IOException || e is InvalidOperationException)
            {
                NagiLog.Info("Steam web: " + what + " failed (" + e.GetType().Name + ")");
                return SteamWebAnswer.Failed(-1);
            }
        }

        private static KeyValuePair<string, int> Download(string url, string form)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Timeout = 15000;
            request.ReadWriteTimeout = 15000;
            request.UserAgent = "Nagi";
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            if (form != null)
            {
                request.Method = "POST";
                request.ContentType = "application/x-www-form-urlencoded";
                var bytes = System.Text.Encoding.UTF8.GetBytes(form);
                request.ContentLength = bytes.Length;
                using (var body = request.GetRequestStream()) body.Write(bytes, 0, bytes.Length);
            }

            using (var response = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                int.TryParse(response.Headers["x-eresult"], out var result);
                return new KeyValuePair<string, int>(reader.ReadToEnd(), result);
            }
        }

        // Sign out: the log-off message ends the login in Steam, over the session in use or a short logon of its own;
        // then the saved login goes.
        public void SignOut()
        {
            var current = login;
            if (current == null || !current.SignedIn) return;
            var account = current.AccountName;
            var refresh = current.RefreshToken;
            var socket = live;
            var send = socket != null && socket.Open ? SendLogOffAsync(socket) : Task.Run(() => LogOnToLogOffAsync(account, refresh));
            lock (gate) logOffSending = send;
            send.ContinueWith(t => NagiLog.Info("Steam: sign out: " + (t.IsFaulted
                ? "the log off failed (" + t.Exception.GetBaseException().GetType().Name + "); the device stays in Steam's Authorized devices"
                : "Steam ended the login")));
            current.Forget("signed out in Nagi settings");
        }

        private static async Task SendLogOffAsync(SteamSocket socket)
        {
            await socket.SendAsync(new SteamPacket { EMsg = ClientLogOff }, 5000).ConfigureAwait(false);
            await Task.Delay(800).ConfigureAwait(false);
        }

        private async Task LogOnToLogOffAsync(string account, string refresh)
        {
            var servers = Servers();
            if (servers.Count == 0) throw new WebException("no Steam server list");
            var socket = new SteamSocket();
            var logOn = new TaskCompletionSource<SteamPacket>();
            socket.OnPacket = packet =>
            {
                if (packet.EMsg == ClientLogOnResponse) logOn.TrySetResult(packet);
            };
            await socket.ConnectAsync(servers[serverTurn++ % servers.Count], 10000, CancellationToken.None).ConfigureAwait(false);
            try
            {
                var receiving = socket.ReceiveLoopAsync();
                await socket.SendAsync(new SteamPacket { EMsg = ClientHello, Body = new SteamProtoWriter().Varint(1, ProtocolVersion).ToArray() }).ConfigureAwait(false);
                await socket.SendAsync(new SteamPacket { EMsg = ClientLogon, SteamId = SteamRules.SteamIdBase, Body = LogonBody(account, refresh) }).ConfigureAwait(false);
                if (await Task.WhenAny(logOn.Task, receiving, Task.Delay(15000)).ConfigureAwait(false) != logOn.Task) throw new TimeoutException("no logon answer");
                var result = Proto(logOn.Task.Result).I32(1, 2);
                if (result != 1)
                {
                    if (SteamRules.LoginRefused(result)) return;
                    throw new InvalidOperationException("logon result " + result);
                }

                socket.SteamId = logOn.Task.Result.SteamId;
                socket.SessionId = logOn.Task.Result.SessionId;
                await SendLogOffAsync(socket).ConfigureAwait(false);
            }
            finally
            {
                await socket.CloseAsync().ConfigureAwait(false);
            }
        }

        // Steam's server list, kept a day for the cell the last logon gave.
        private List<string> Servers()
        {
            List<string> cached = null;
            uint listCell = 0;
            var fetched = DateTime.MinValue;
            try
            {
                if (File.Exists(serversFile))
                {
                    var lines = File.ReadAllLines(serversFile);
                    var head = lines.Length > 0 ? lines[0].Split(' ') : new string[0];
                    if (head.Length == 4 && head[0] + " " + head[1] == ServersHeader && uint.TryParse(head[2], out listCell) && long.TryParse(head[3], out var ticks))
                    {
                        fetched = new DateTime(ticks, DateTimeKind.Utc);
                        cached = lines.Skip(1).Where(IsEndpoint).ToList();
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                NagiLog.Info("Steam: the server list file could not be read (" + e.GetType().Name + ")");
            }

            uint cell;
            lock (gate)
            {
                if (cellId == 0) cellId = listCell;
                cell = cellId;
            }

            if (cached != null && cached.Count > 0 && listCell == cell && DateTime.UtcNow - fetched < TimeSpan.FromDays(1)) return cached;
            try
            {
                string text;
                using (var web = new WebClient())
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    web.Headers[HttpRequestHeader.UserAgent] = "Nagi";
                    text = web.DownloadString("https://api.steampowered.com/ISteamDirectory/GetCMListForConnect/v1/?cellid=" + cell + "&cmtype=websockets");
                }

                var found = ParseServers(text);
                if (found.Count > 0)
                {
                    File.WriteAllLines(serversFile, new[] { ServersHeader + " " + cell + " " + DateTime.UtcNow.Ticks }.Concat(found));
                    NagiLog.Info("Steam: " + found.Count + " servers from Steam's list (cell " + cell + ")");
                    return found;
                }

                NagiLog.Info("Steam: Steam's server list was empty");
            }
            catch (Exception e) when (e is WebException || e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
            {
                NagiLog.Info("Steam: Steam's server list could not be had (" + e.GetType().Name + ")");
            }

            return cached ?? new List<string>();
        }

        public static List<string> ParseServers(string json)
        {
            var root = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            var response = root != null && root.TryGetValue("response", out var r) ? r as Dictionary<string, object> : null;
            var list = response != null && response.TryGetValue("serverlist", out var l) ? l as object[] : null;
            return (list ?? new object[0]).OfType<Dictionary<string, object>>()
                .Where(x => x.TryGetValue("type", out var type) && type as string == "websockets")
                .Select(x => x.TryGetValue("endpoint", out var endpoint) ? endpoint as string : null)
                .Where(IsEndpoint)
                .ToList();
        }

        private static bool IsEndpoint(string endpoint) => endpoint != null && Regex.IsMatch(endpoint, @"^[A-Za-z0-9.\-]+:\d+$");

        private void KeepCell(uint cell)
        {
            lock (gate)
            {
                if (cell == 0 || cell == cellId) return;
                cellId = cell;
            }

            NagiLog.Info("Steam: cell " + cell + "; the server list follows it next time");
        }

        public void RaiseChanged()
        {
            if (ui == null || Interlocked.Exchange(ref changePending, 1) == 1) return;
            var wait = Math.Max(0, 1000 - (DateTime.UtcNow - lastChanged).TotalMilliseconds);
            Task.Delay((int)wait).ContinueWith(_ => OnUi(() =>
            {
                changePending = 0;
                lastChanged = DateTime.UtcNow;
                try
                {
                    Changed?.Invoke();
                }
                catch (Exception e)
                {
                    NagiLog.Error("Steam: a change listener failed", e);
                }
            }));
        }

        private void SetState(SteamState state)
        {
            if (State == state) return;
            if (state == SteamState.Online && SettleLeft > TimeSpan.Zero)
                Interlocked.Exchange(ref settleUntil, (DateTime.UtcNow + AfterLogon).Ticks);
            State = state;
            RaiseChanged();
        }

        private void OnUi(Action action)
        {
            if (ui == null || ui.CheckAccess())
            {
                action();
                return;
            }

            ui.BeginInvoke(action);
        }

        private static void Background(Task task, string what) =>
            task.ContinueWith(t => NagiLog.Info("Steam: " + what + " failed (" + t.Exception.GetBaseException().GetType().Name + ")"), TaskContinuationOptions.OnlyOnFaulted);
    }

    public sealed class SteamWebAnswer
    {
        private SteamWebAnswer(string text, int status, int result)
        {
            Text = text;
            Status = status;
            Result = result;
        }

        public string Text { get; }

        // 200 when answered; 0 without a token; -1 without an answer; else the HTTP status.
        public int Status { get; }

        // Steam's own result code, from the x-eresult header: 1 is done, 0 when Steam gave none.
        public int Result { get; }

        public bool Done => Answered && (Result == 0 || Result == 1);

        public bool Answered => Text != null;

        public static SteamWebAnswer Ok(string text, int result = 0) => new SteamWebAnswer(text, 200, result);

        public static SteamWebAnswer Failed(int status) => new SteamWebAnswer(null, status, 0);
    }
}
