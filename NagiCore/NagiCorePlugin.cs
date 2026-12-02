using System;
using Playnite.SDK;
using Playnite.SDK.Plugins;

namespace Nagi.Core
{
    public class NagiCorePlugin : GenericPlugin
    {
        public static readonly Guid PluginId = Guid.Parse("9b9f6bd5-3100-4149-837e-981c786bdd10");

        public override Guid Id => PluginId;

        public NagiCorePlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties { HasSettings = false };
        }
    }
}
