using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Preview;

namespace Tizen.Applications
{
    /// <summary>A package's install, update or uninstall in progress.</summary>
    public enum PackageEventState { Completed = 2, Failed = 3, Processing = 1, Started = 0 }

    /// <summary>What a package event says: which package and how far.</summary>
    public class PackageManagerEventArgs : EventArgs
    {
        internal PackageManagerEventArgs(string id, PackageEventState state) { PackageId = id; State = state; }

        public string PackageId { get; }
        public PackageEventState State { get; }
    }

    /// <summary>The TV's package events. The preview installs nothing: they never come.</summary>
    public static class PackageManager
    {
        public static event EventHandler<PackageManagerEventArgs> InstallProgressChanged;
        public static event EventHandler<PackageManagerEventArgs> UninstallProgressChanged;
        public static event EventHandler<PackageManagerEventArgs> UpdateProgressChanged;

        /// <summary>Not used: keeps the compiler from warning about events the preview never raises.</summary>
        internal static bool Listened => InstallProgressChanged != null || UninstallProgressChanged != null || UpdateProgressChanged != null;

        /// <summary>The package of a fake app (its id before the dot, as <see cref="ApplicationInfo.PackageId"/>); an unknown id fails like the TV's.</summary>
        public static Package GetPackage(string packageId)
        {
            var app = FakeApps.All.FirstOrDefault(a => new ApplicationInfo(a.id).PackageId == packageId);
            if (app.id == null) throw new ArgumentException("Failed to create package handle: " + packageId);
            return new Package(packageId, app.label, app.type == "webapp" ? PackageType.WGT : PackageType.TPK);
        }
    }

    public enum PackageType { UNKNOWN = 0, TPK = 1, WGT = 2, RPM = 3 }

    /// <summary>An installed package: version 1.0.0, no privileges, not a system package.</summary>
    public class Package
    {
        internal Package(string id, string label, PackageType type) { Id = id; Label = label; PackageType = type; }

        public string Id { get; }
        public string Label { get; }
        public string IconPath => "";
        public string Version => "1.0.0";
        public PackageType PackageType { get; }
        public string RootPath => "/opt/usr/apps/" + Id;
        public bool IsSystemPackage => false;
        public bool IsRemovable => true;
        public bool IsPreloaded => false;
        public IEnumerable<string> Privileges => new string[0];
    }
}
