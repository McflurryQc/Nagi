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

        public static async Task<StreamResult> Read(int port, string token, string pin, CancellationToken cancellation)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                var request = (HttpWebRequest)WebRequest.Create(new UriBuilder("https", "127.0.0.1", port, "/api/clients/list").Uri);
                request.Method = "GET";
                request.Proxy = null;
                request.AllowAutoRedirect = false;
                request.KeepAlive = false;
                request.ConnectionGroupName = "Nagi Vibepollo " + pin;
                request.Headers[HttpRequestHeader.CacheControl] = "no-cache";
                request.Headers[HttpRequestHeader.Authorization] = "Bearer " + token;
                var rejectedCertificate = false;
                string fingerprint = null;
                request.ServerCertificateValidationCallback = (sender, certificate, chain, errors) =>
                {
                    fingerprint = FingerprintOf(certificate);
                    var accepted = AcceptsCertificate(pin, fingerprint, errors);
                    rejectedCertificate = !accepted;
                    return accepted;
                };

                using (timeout.Token.Register(request.Abort))
                {
                    try
                    {
                        using (var response = (HttpWebResponse)await request.GetResponseAsync().ConfigureAwait(false))
                        using (var reader = new StreamReader(response.GetResponseStream()))
                        {
                            if (response.StatusCode != HttpStatusCode.OK) return new StreamResult(StreamStatus.InvalidResponse);
                            var content = new StringBuilder();
                            var buffer = new char[4096];
                            int read;
                            while ((read = await reader.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) != 0)
                            {
                                if (content.Length + read > MaxResponseLength) return new StreamResult(StreamStatus.InvalidResponse);
                                content.Append(buffer, 0, read);
                            }

                            cancellation.ThrowIfCancellationRequested();
                            return Parse(content.ToString());
                        }
                    }
                    catch (WebException error)
                    {
                        using (var response = error.Response as HttpWebResponse)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            if (rejectedCertificate) return new StreamResult(StreamStatus.CertificateRejected, fingerprint: fingerprint);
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
