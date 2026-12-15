using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace Nagi.Core
{
    internal sealed class PlayniteSettingsSource : ISettingsSource
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private readonly object settings;
        private readonly object fullscreen;
        private readonly MethodInfo save;
        private readonly MethodInfo saveFullscreen;
        private readonly Dictionary<string, PropertyInfo> properties = new Dictionary<string, PropertyInfo>();
        private readonly Action<string> log;
        private readonly Action<bool> register;

        internal static object Application => Type.GetType("Playnite.PlayniteApplication, Playnite")
            ?.GetProperty("Current", BindingFlags.Static | BindingFlags.Public)?.GetValue(null);

        internal static PlayniteSettingsSource Find()
        {
            var app = Application;
            var settings = app?.GetType().GetProperty("AppSettings", Instance)?.GetValue(app);
            var integration = Type.GetType("Playnite.SystemIntegration, Playnite");
            var register = FindRegistration(settings, new[] { integration }, NagiLog.Info);
            if (register == null)
            {
                var assemblies = AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name.StartsWith("Playnite", StringComparison.Ordinal));
                register = FindRegistration(settings, assemblies.SelectMany(LoadableTypes), NagiLog.Info);
            }
            return new PlayniteSettingsSource(settings, register);
        }

        internal PlayniteSettingsSource(object settings, Action<bool> register = null, Action<string> log = null)
        {
            this.settings = settings;
            this.register = register;
            this.log = log ?? NagiLog.Info;
            fullscreen = settings?.GetType().GetProperty("Fullscreen", Instance)?.GetValue(settings);
            save = Method(settings, "SaveSettings");
            saveFullscreen = Method(fullscreen, "SaveSettings") ?? Method(fullscreen, "Save");
            this.log("Playnite settings: " + (save == null ? "AppSettings.SaveSettings unavailable" : save.DeclaringType.FullName + "." + save.Name)
                + (saveFullscreen == null ? "" : " and " + saveFullscreen.DeclaringType.FullName + "." + saveFullscreen.Name));
            if (register == null) this.log("Playnite settings: boot registration unavailable");
        }

        private static MethodInfo Method(object owner, string name) =>
            owner?.GetType().GetMethod(name, Instance, null, Type.EmptyTypes, null);

        private static IEnumerable<Type> LoadableTypes(Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { return e.Types; }
        }

        internal static Action<bool> FindRegistration(object settings, IEnumerable<Type> types, Action<string> log)
        {
            foreach (var type in types.Where(t => t?.Name == "SystemIntegration"))
            {
                const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
                const string name = "SetBootupStateRegistration";
                var tray = settings?.GetType().GetProperty("StartOnBootClosedToTray");
                var method = tray?.PropertyType == typeof(bool) ? type.GetMethod(name, flags, null, new[] { typeof(bool), typeof(bool) }, null) : null;
                if (method != null)
                {
                    log("Playnite settings: " + type.FullName + "." + method);
                    return value => method.Invoke(null, new[] { (object)value, tray.GetValue(settings) });
                }
                method = type.GetMethod(name, flags, null, new[] { typeof(bool) }, null);
                if (method != null)
                {
                    log("Playnite settings: " + type.FullName + "." + method);
                    return value => method.Invoke(null, new object[] { value });
                }
            }
            return null;
        }

        public object Values => this;
        internal bool CanRegister => register != null;
        internal bool CanSave => save != null;
        private object Owner(string key) => key.StartsWith("Fullscreen.", StringComparison.Ordinal) ? fullscreen : settings;

        internal Type TypeOf(string key) => Property(key)?.PropertyType;

        private PropertyInfo Property(string key)
        {
            if (!properties.TryGetValue(key, out var property))
            {
                property = Owner(key)?.GetType().GetProperty(key.Substring(key.LastIndexOf('.') + 1), Instance);
                if (property?.CanRead != true || !property.CanWrite) property = null;
                properties.Add(key, property);
                if (property == null) log("Playnite settings: missing " + key);
                else if (property.PropertyType.IsEnum)
                    log("Playnite settings: " + key + " members: " + string.Join(", ", Enum.GetNames(property.PropertyType)));
            }
            return property;
        }

        internal T Read<T>(string key)
        {
            var value = Property(key).GetValue(Owner(key));
            return (T)Convert.ChangeType(value, typeof(T), CultureInfo.InvariantCulture);
        }

        internal void Write(string key, object value)
        {
            var property = Property(key);
            var converted = property.PropertyType.IsEnum ? Enum.Parse(property.PropertyType, (string)value)
                : Convert.ChangeType(value, property.PropertyType, CultureInfo.InvariantCulture);
            var owner = Owner(key);
            var old = property.GetValue(owner);
            property.SetValue(owner, converted);
            if (key == "StartOnBoot")
            {
                try { register((bool)converted); }
                catch { property.SetValue(owner, old); throw; }
            }
        }

        public void Update(SettingRow row, object value)
        {
            row.Write(this, value);
            save.Invoke(settings, null);
            saveFullscreen?.Invoke(fullscreen, null);
        }
    }
}
