using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    public sealed class StreamConnection
    {
        public int Port { get; set; } = VibepolloClient.DefaultPort;
        public string ProtectedToken { get; set; }
        public string Pin { get; set; }

        public bool Matches(StreamConnection other) =>
            Port == other.Port && ProtectedToken == other.ProtectedToken && Pin == other.Pin;
    }

    public sealed class StreamDevice
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public bool StreamLook { get; set; }
        public CoverSize? CoverSize { get; set; }
        public Guid? ProfileId { get; set; }

        [ScriptIgnore]
        public string Label => string.IsNullOrWhiteSpace(Name) ? Words.Say("NagiCoreTextUnnamedDevice") : Name;
    }

    public sealed class StreamDeviceStore
    {
        internal string ConnectionPath { get; }
        private readonly string devicesPath;

        public StreamDeviceStore(string dataDir)
        {
            ConnectionPath = Path.Combine(dataDir, "stream-connection.json");
            devicesPath = Path.Combine(dataDir, "stream-devices.json");
        }

        public StreamConnection ReadConnection() => Read<StreamConnection>(ConnectionPath);
        public List<StreamDevice> ReadDevices() => Read<List<StreamDevice>>(devicesPath);
        public void WriteConnection(StreamConnection connection) => Write(ConnectionPath, connection);
        public void WriteDevices(List<StreamDevice> devices) => Write(devicesPath, devices);

        private static T Read<T>(string path) where T : new()
        {
            try
            {
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
                using (var reader = new StreamReader(file))
                {
                    var value = new JavaScriptSerializer().Deserialize<T>(reader.ReadToEnd());
                    return value == null ? new T() : value;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is ArgumentException || error is InvalidOperationException)
            {
                return new T();
            }
        }

        private static void Write<T>(string path, T value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, new JavaScriptSerializer().Serialize(value), new UTF8Encoding(false));
                if (File.Exists(path)) Replace(temp, path);
                else File.Move(temp, path);
            }
            finally
            {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        private static void Replace(string temp, string path)
        {
            const int sharingViolation = unchecked((int)0x80070020);
            const int unableToRemoveReplaced = unchecked((int)0x80070497);
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    File.Replace(temp, path, null);
                    return;
                }
                catch (IOException error) when (attempt < 4 &&
                    (error.HResult == sharingViolation || error.HResult == unableToRemoveReplaced))
                {
                    // Both files keep their names when a busy destination prevents replacement.
                    Thread.Sleep(25 * (attempt + 1));
                }
            }
        }
    }
}
