using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace Nagi.Core
{
    public class SettingsStore
    {
        private static readonly PropertyInfo[] Properties = typeof(NagiSettings)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.CanWrite)
            .ToArray();

        private readonly string filePath;
        private readonly Action<string, Exception> onError;
        private string savedText;

        public NagiSettings Current { get; private set; } = new NagiSettings();

        public event EventHandler Changed;

        public SettingsStore(string filePath, Action<string, Exception> onError = null)
        {
            this.filePath = filePath;
            this.onError = onError ?? NagiLog.Error;
        }

        public void Load()
        {
            Current = Read();
            savedText = Serialize(Current);
        }

        public bool Reload()
        {
            var settings = Read();
            var text = Serialize(settings);
            if (text == Serialize(Current)) return false;

            Current = settings;
            savedText = text;
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }

        public void Update(Action<NagiSettings> change)
        {
            var settings = Current.Clone();
            change(settings);
            Normalize(settings);
            var text = Serialize(settings);
            if (text == Serialize(Current)) return;

            Current = settings;
            Save(text);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private NagiSettings Read()
        {
            var settings = new NagiSettings();
            if (!File.Exists(filePath)) return settings;

            Dictionary<string, object> values;
            try
            {
                values = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(filePath));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
            {
                onError("Settings could not be read, using defaults", e);
                return settings;
            }

            if (values == null) return settings;
            foreach (var property in Properties)
            {
                if (!values.TryGetValue(property.Name, out var raw)) continue;
                if (TryConvert(raw, property.PropertyType, out var value))
                {
                    property.SetValue(settings, value);
                }
                else
                {
                    onError($"Setting {property.Name} has an invalid value \"{raw}\", using the default", null);
                }
            }

            Normalize(settings);
            return settings;
        }

        private void Save(string text)
        {
            if (text == savedText) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(filePath));
                var temp = filePath + ".tmp";
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                if (File.Exists(filePath)) File.Replace(temp, filePath, null);
                else File.Move(temp, filePath);
                savedText = text;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                onError("Settings could not be saved", e);
            }
        }

        private static void Normalize(NagiSettings settings)
        {
            settings.Corners = Math.Max(NagiSettings.MinCorners, Math.Min(NagiSettings.MaxCorners, settings.Corners));
            settings.Palette = string.IsNullOrWhiteSpace(settings.Palette) ? Palette.DefaultId : settings.Palette.Trim();
            settings.Accent = settings.Accent?.Trim() ?? "";
            settings.SteamGridDbKey = settings.SteamGridDbKey?.Trim() ?? "";
            settings.DefaultShelf = string.IsNullOrWhiteSpace(settings.DefaultShelf) ? new NagiSettings().DefaultShelf : settings.DefaultShelf.Trim();
        }

        private static bool TryConvert(object raw, Type type, out object value)
        {
            value = null;
            if (type == typeof(string))
            {
                value = raw as string;
                return value != null;
            }

            if (type == typeof(bool))
            {
                if (!(raw is bool)) return false;
                value = raw;
                return true;
            }

            if (type == typeof(int))
            {
                if (raw is int || raw is long || raw is decimal || raw is double)
                {
                    var number = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
                    if (number < int.MinValue || number > int.MaxValue) return false;
                    value = (int)Math.Round(number);
                    return true;
                }

                return false;
            }

            if (type.IsEnum && raw is string name && Enum.GetNames(type).Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                value = Enum.Parse(type, name, true);
                return true;
            }

            return false;
        }

        private static string Serialize(NagiSettings settings)
        {
            var serializer = new JavaScriptSerializer();
            var lines = Properties.Select(p =>
            {
                var value = p.GetValue(settings);
                var json = p.PropertyType.IsEnum ? serializer.Serialize(value.ToString()) : serializer.Serialize(value);
                return "  " + serializer.Serialize(p.Name) + ": " + json;
            });
            return "{" + Environment.NewLine + string.Join("," + Environment.NewLine, lines) + Environment.NewLine + "}" + Environment.NewLine;
        }
    }
}
