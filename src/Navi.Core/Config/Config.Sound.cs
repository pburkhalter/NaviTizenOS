using System.Collections.Generic;

namespace Navi.Core
{
    // Klänge (`sound`, Android's keys and defaults): effects and their volume, the tick, the fairy's call, the
    // background music on Start and an own music file.
    public sealed partial class Config
    {
        /// <summary>Sound effects (`sound.effects`, default on).</summary>
        public bool SoundEffects { get => Bool("sound", "effects", true); set => Put("sound", "effects", value); }

        /// <summary>The effects' volume 0..100 (`sound.volume`, default 5: owner 2026-11-27, both apps).</summary>
        public int SoundVolume { get => (int)Clamp(Int("sound", "volume", 5), 0, 100); set => Put("sound", "volume", (int)Clamp(value, 0, 100)); }

        /// <summary>The tick on every focus move (`sound.tick`, default on: owner 2026-11-27, both apps).</summary>
        public bool SoundTick { get => Bool("sound", "tick", true); set => Put("sound", "tick", value); }

        /// <summary>The fairy's call (`sound.call`, default on).</summary>
        public bool SoundCall { get => Bool("sound", "call", true); set => Put("sound", "call", value); }

        /// <summary>Background music on Start (`sound.music`, default off).</summary>
        public bool Music { get => Bool("sound", "music", false); set => Put("sound", "music", value); }

        /// <summary>The music's volume 0..100 (`sound.musicVolume`, 10; owner 2026-11-27).</summary>
        public int MusicVolume { get => (int)Clamp(Int("sound", "musicVolume", 10), 0, 100); set => Put("sound", "musicVolume", (int)Clamp(value, 0, 100)); }

        /// <summary>The name of the own music file uploaded on the phone page (`sound.musicName`, at most 80 characters), null = none.</summary>
        public string MusicName
        {
            get { var v = Str("sound", "musicName", null); return string.IsNullOrEmpty(v) ? null : v; }
            set
            {
                if (string.IsNullOrEmpty(value)) Remove("sound", "musicName");
                else Put("sound", "musicName", value.Length > 80 ? value.Substring(0, 80) : value);
            }
        }
    }
}
