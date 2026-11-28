using System.Collections.Generic;

namespace Navi.Core.Player
{
    /// <summary>
    /// The season's episodes as the player menu's ⏮ and Folgen use them (the pure part of Android's
    /// player/PlayerMenu.kt, so it is a CoreCheck case; the menu itself is the player screen's, P23).
    /// </summary>
    public static class Episodes
    {
        /// <summary>The episode before [id] in [list] (in the library's order), or null.</summary>
        public static MediaItem Before(IReadOnlyList<MediaItem> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
                if (list[i].Id == id) return i > 0 ? list[i - 1] : null;
            return null;
        }
    }
}
