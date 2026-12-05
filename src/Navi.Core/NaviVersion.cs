using System;
using System.Linq;
using System.Reflection;

namespace Navi.Core
{
    /// <summary>Navi's version on Samsung TVs (keep it equal to tizen-manifest.xml's version).</summary>
    public static class NaviVersion
    {
        public const string Value = "0.2.0";

        /// <summary>The app assembly's metadata key for its build time (src/Navi/BuildTime.targets: the commit's time, Unix seconds).</summary>
        public const string BuildTimeKey = "NaviBuildTime";

        static readonly Lazy<long?> built = new Lazy<long?>(() => BuiltOf(Assembly.GetEntryAssembly()));

        /// <summary>
        /// When the running app was built (Einstellungen → System, Android's BuildConfig.BUILD_TIME): the time of the commit
        /// it was built from (reproducible: a commit always builds the same package), epoch ms; null: not known (no git at
        /// build time, or another entry assembly such as the checks).
        /// </summary>
        public static long? BuiltMs => built.Value;

        /// <summary>[a]'s <see cref="BuildTimeKey"/> as epoch ms, or null.</summary>
        public static long? BuiltOf(Assembly a)
        {
            try
            {
                var v = a?.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(m => m.Key == BuildTimeKey)?.Value;
                return long.TryParse(v, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long s) && s > 0
                    ? s * 1000 : (long?)null;
            }
            catch (Exception) { return null; }
        }
    }
}
