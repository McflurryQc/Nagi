using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    public enum StreamStatus
    {
        NotConfigured, Checking, Offline, Connected, Multiple, UnknownDevice,
        Unavailable, TokenRejected, CertificateRejected, InvalidResponse
    }

    public enum CloseResult { Closed, TokenRejected, NotAllowed, CertificateRejected, Unavailable, TimedOut, InvalidResponse, NotStreaming }

    public sealed class StreamResult
    {
        public StreamResult(StreamStatus status, string id = null, string name = null, string fingerprint = null)
        {
            Status = status;
            Id = id;
            Name = name;
            Fingerprint = fingerprint;
        }

        public StreamStatus Status { get; }
        public string Id { get; }
        public string Name { get; }
        public string Fingerprint { get; }

        public bool ReadClientList => Status == StreamStatus.Offline || Status == StreamStatus.Connected ||
            Status == StreamStatus.Multiple || Status == StreamStatus.UnknownDevice;
    }

    public static class VibepolloClient
    {
        public const int DefaultPort = 47990;
        private const int MaxResponseLength = 1024 * 1024;
        private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(15);

        public static async Task<StreamResult> Read(int port, string token, string pin, CancellationToken cancellation)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                var call = new PinnedCall(port, "/api/clients/list", "GET", token, pin);
                using (timeout.Token.Register(call.Request.Abort))
                {
                    try
                    {
                        using (var response = (HttpWebResponse)await call.Request.GetResponseAsync().ConfigureAwait(false))
                        {
                            if (response.StatusCode != HttpStatusCode.OK) return new StreamResult(StreamStatus.InvalidResponse);
                            var content = await ReadLimited(response).ConfigureAwait(false);
                            cancellation.ThrowIfCancellationRequested();
                            return content == null ? new StreamResult(StreamStatus.InvalidResponse) : Parse(content);
                        }
                    }
                    catch (WebException error)
                    {
                        using (var response = error.Response as HttpWebResponse)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            if (call.RejectedCertificate) return new StreamResult(StreamStatus.CertificateRejected, fingerprint: call.Fingerprint);
                            if (response?.StatusCode == HttpStatusCode.Unauthorized || response?.StatusCode == HttpStatusCode.Forbidden)
                                return new StreamResult(StreamStatus.TokenRejected);
                            return new StreamResult(response == null || (int)response.StatusCode >= 500
                                ? StreamStatus.Unavailable : StreamStatus.InvalidResponse);
                        }
                    }
                    catch (IOException)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        return new StreamResult(StreamStatus.Unavailable);
                    }
                }
            }
        }

        // Vibepollo closes the app it streams, which ends the stream; it runs the app's undo commands before answering.
        public static async Task<CloseResult> CloseApp(int port, string token, string pin, CancellationToken cancellation)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                timeout.CancelAfter(CloseTimeout);
                var call = new PinnedCall(port, "/api/apps/close", "POST", token, pin);
                call.Request.ContentType = "application/json";
                var body = Encoding.UTF8.GetBytes("{}");
                call.Request.ContentLength = body.Length;
                using (timeout.Token.Register(call.Request.Abort))
                {
                    try
                    {
                        using (var stream = await call.Request.GetRequestStreamAsync().ConfigureAwait(false))
                            await stream.WriteAsync(body, 0, body.Length).ConfigureAwait(false);
                        using (var response = (HttpWebResponse)await call.Request.GetResponseAsync().ConfigureAwait(false))
                        {
                            var content = await ReadLimited(response).ConfigureAwait(false);
                            cancellation.ThrowIfCancellationRequested();
                            return CloseOutcome((int)response.StatusCode, content, false, false);
                        }
                    }
                    catch (WebException error)
                    {
                        using (var response = error.Response as HttpWebResponse)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            return CloseOutcome((int?)response?.StatusCode, null, call.RejectedCertificate, timeout.IsCancellationRequested);
                        }
                    }
                    catch (IOException)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        return CloseOutcome(null, null, call.RejectedCertificate, timeout.IsCancellationRequested);
                    }
                }
            }
        }

        public static CloseResult CloseOutcome(int? statusCode, string content, bool rejectedCertificate, bool timedOut)
        {
            if (rejectedCertificate) return CloseResult.CertificateRejected;
            if (statusCode == null) return timedOut ? CloseResult.TimedOut : CloseResult.Unavailable;
            if (statusCode == 401) return CloseResult.TokenRejected;
            if (statusCode == 403) return CloseResult.NotAllowed;
            if (statusCode >= 500) return CloseResult.Unavailable;
            if (statusCode < 200 || statusCode >= 300) return CloseResult.InvalidResponse;
            if (string.IsNullOrWhiteSpace(content)) return CloseResult.Closed;
            try
            {
                var root = new JavaScriptSerializer { MaxJsonLength = MaxResponseLength }.DeserializeObject(content) as Dictionary<string, object>;
                return root != null && root.TryGetValue("status", out var status) && status is bool success && !success
                    ? CloseResult.InvalidResponse : CloseResult.Closed;
            }
            catch (Exception error) when (error is ArgumentException || error is InvalidOperationException)
            {
                return CloseResult.Closed;
            }
        }

        private static async Task<string> ReadLimited(HttpWebResponse response)
        {
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                var content = new StringBuilder();
                var buffer = new char[4096];
                int read;
                while ((read = await reader.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) != 0)
                {
                    if (content.Length + read > MaxResponseLength) return null;
                    content.Append(buffer, 0, read);
                }
                return content.ToString();
            }
        }

        // One request to the local host, accepting a certificate Windows trusts or the one the player confirmed.
        private sealed class PinnedCall
        {
            public PinnedCall(int port, string path, string method, string token, string pin)
            {
                Request = (HttpWebRequest)WebRequest.Create(new UriBuilder("https", "127.0.0.1", port, path).Uri);
                Request.Method = method;
                Request.Proxy = null;
                Request.AllowAutoRedirect = false;
                Request.KeepAlive = false;
                Request.ConnectionGroupName = "Nagi Vibepollo " + pin;
                Request.Headers[HttpRequestHeader.CacheControl] = "no-cache";
                Request.Headers[HttpRequestHeader.Authorization] = "Bearer " + token;
                Request.ServerCertificateValidationCallback = (sender, certificate, chain, errors) =>
                {
                    Fingerprint = FingerprintOf(certificate);
                    var accepted = AcceptsCertificate(pin, Fingerprint, errors);
                    RejectedCertificate = !accepted;
                    return accepted;
                };
            }

            public HttpWebRequest Request { get; }
            public bool RejectedCertificate { get; private set; }
            public string Fingerprint { get; private set; }
        }

        public static string Grouped(string fingerprint) => string.Join(" ",
            Enumerable.Range(0, (fingerprint.Length + 3) / 4).Select(i => fingerprint.Substring(i * 4, Math.Min(4, fingerprint.Length - i * 4))));

        public static bool ValidToken(string token) => !string.IsNullOrEmpty(token) && token.Length <= 512 &&
            token.All(ch => ch > ' ' && ch < '\u007f');

        public static bool AcceptsCertificate(string pin, string fingerprint, SslPolicyErrors errors)
        {
            if (string.IsNullOrEmpty(fingerprint) || (errors & SslPolicyErrors.RemoteCertificateNotAvailable) != 0) return false;
            if (string.IsNullOrEmpty(pin)) return errors == SslPolicyErrors.None;
            return string.Equals(pin, fingerprint, StringComparison.OrdinalIgnoreCase);
        }

        private static string FingerprintOf(X509Certificate certificate)
        {
            if (certificate == null) return null;
            using (var sha256 = SHA256.Create())
                return BitConverter.ToString(sha256.ComputeHash(certificate.GetRawCertData())).Replace("-", "");
        }

        public static StreamResult Parse(string json)
        {
            var invalid = new StreamResult(StreamStatus.InvalidResponse);
            try
            {
                var root = new JavaScriptSerializer { MaxJsonLength = MaxResponseLength, RecursionLimit = 24 }
                    .DeserializeObject(json) as Dictionary<string, object>;
                if (root == null || !root.TryGetValue("status", out var status) || !(status is bool success) || !success ||
                    !root.TryGetValue("named_certs", out var clients) || !(clients is IList rows)) return invalid;

                var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var count = 0;
                string id = null;
                string name = null;
                foreach (var item in rows)
                {
                    if (!(item is Dictionary<string, object> row) || !row.TryGetValue("connected", out var value) ||
                        !(value is bool connected)) return invalid;
                    row.TryGetValue("uuid", out var rawId);
                    var pairedId = (rawId as string)?.Trim();
                    if (pairedId != null && (pairedId.Length > 128 || pairedId.Any(char.IsControl))) pairedId = null;
                    if (!string.IsNullOrEmpty(pairedId) && !ids.Add(pairedId)) return invalid;
                    if (!connected) continue;
                    count++;
                    id = pairedId;
                    row.TryGetValue("name", out var rawName);
                    name = CleanName(rawName as string);
                }

                if (count == 0) return new StreamResult(StreamStatus.Offline);
                if (count > 1) return new StreamResult(StreamStatus.Multiple);
                return string.IsNullOrEmpty(id) ? new StreamResult(StreamStatus.UnknownDevice)
                    : new StreamResult(StreamStatus.Connected, id, name);
            }
            catch (Exception error) when (error is ArgumentException || error is InvalidOperationException)
            {
                return invalid;
            }
        }

        private static string CleanName(string name) => name == null ? null :
            new string(name.Where(ch => !char.IsControl(ch)).Take(96).ToArray()).Trim();
    }
}
