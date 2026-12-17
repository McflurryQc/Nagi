using System;
using System.Linq;
using System.Reflection;

namespace Nagi.Core
{
    // Playnite's own package checks and install queue (Playnite.Plugins.ExtensionInstaller). The SDK has no install
    // call, and a double-clicked package asks once per file; these show nothing and Playnite installs the queue at its
    // next start, so one restart finishes both packages.
    internal sealed class PlayniteInstaller : IPackageInstaller
    {
        private const string InstallerType = "Playnite.Plugins.ExtensionInstaller";
        private readonly MethodInfo verifyExtension;
        private readonly MethodInfo verifyTheme;
        private readonly MethodInfo extensionManifest;
        private readonly MethodInfo themeManifest;
        private readonly MethodInfo queue;

        private PlayniteInstaller(Type installer)
        {
            verifyExtension = Method(installer, "VerifyExtensionPackage");
            verifyTheme = Method(installer, "VerifyThemePackage");
            extensionManifest = Method(installer, "GetPackedExtensionManifest");
            themeManifest = Method(installer, "GetPackedThemeManifest");
            queue = Method(installer, "QueuePackageInstall");
        }

        // Null when this Playnite has no such installer; the update then falls back to the release page.
        public static PlayniteInstaller Find()
        {
            var installer = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Playnite")?.GetType(InstallerType);
            var found = installer == null ? null : new PlayniteInstaller(installer);
            if (found?.IsComplete == true) return found;
            NagiLog.Info("Updates: Playnite's add-on installer was not found; updates open the release page");
            return null;
        }

        private bool IsComplete => verifyExtension != null && verifyTheme != null && extensionManifest != null && themeManifest != null && queue != null;

        public void Check(UpdatePackage package, string file)
        {
            var theme = package.Kind == UpdatePackageKind.Theme;
            Invoke(theme ? verifyTheme : verifyExtension, file);
            var manifest = Invoke(theme ? themeManifest : extensionManifest, file);
            var id = manifest?.GetType().GetProperty("Id")?.GetValue(manifest) as string;
            var version = UpdateCheck.ParseVersion(manifest?.GetType().GetProperty("Version")?.GetValue(manifest) as string);
            if (id != package.Id || version != package.Version)
                throw new InvalidOperationException($"{file} is {id} {version}, expected {package.Id} {package.Version}");
        }

        public void Schedule(string file) => Invoke(queue, file);

        private static MethodInfo Method(Type type, string name) =>
            type.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(string) }, null);

        private static object Invoke(MethodInfo method, string file)
        {
            try { return method.Invoke(null, new object[] { file }); }
            catch (TargetInvocationException e) when (e.InnerException != null) { throw e.InnerException; }
        }
    }
}
