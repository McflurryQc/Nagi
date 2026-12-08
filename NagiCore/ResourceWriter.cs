using System.Windows;

namespace Nagi.Core
{
    public static class ResourceWriter
    {
        public static void Set(ResourceDictionary resources, string key, object value)
        {
            if (!Equals(resources[key], value)) resources[key] = value;
        }
    }
}
