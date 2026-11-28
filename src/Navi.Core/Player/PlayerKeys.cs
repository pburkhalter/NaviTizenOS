namespace Navi.Core.Player
{
    /// <summary>What a key does in Navi's player (<see cref="PlayerKeys.Of"/>).</summary>
    public enum PlayerKey
    {
        /// <summary>No player key: the chrome shows.</summary>
        None,
        Back, Stop, Ok, TogglePause, Play, Pause, Left, Right, Up, Down,
        /// <summary>Back by <c>BackMs</c> (−10 s).</summary>
        Rewind,
        /// <summary>On by <c>ForwardMs</c> (+30 s).</summary>
        Forward,
        NextEpisode, PreviousEpisode, Subtitles, Info,
    }

    /// <summary>
    /// The player's keys by DALi's key name (Android's PlayerActivity key switch): Samsung's TV key table first — ⏯
    /// "XF86PlayBack", ⏩ "XF86AudioNext", ⏪ "XF86AudioRewind", the track keys ⏭ ⏮ "XF86NextChapter"/"XF86PreviousChapter"
    /// (the names <c>ApiArgs.Keys</c> sends) — then X11's names a keyboard sends (XF86AudioPlayPause, XF86AudioForward,
    /// XF86AudioPrev, space). Which a Samsung remote really sends is an open device check (docs/device-checks.md).
    /// </summary>
    public static class PlayerKeys
    {
        public static PlayerKey Of(string key)
        {
            switch (key)
            {
                case "XF86Back": case "Escape": return PlayerKey.Back;
                case "XF86AudioStop": return PlayerKey.Stop;
                case "Return": case "KP_Enter": case "Select": return PlayerKey.Ok;
                case "XF86PlayBack": case "XF86AudioPlayPause": case "space": return PlayerKey.TogglePause;
                case "XF86AudioPlay": return PlayerKey.Play;
                case "XF86AudioPause": return PlayerKey.Pause;
                case "Left": return PlayerKey.Left;
                case "Right": return PlayerKey.Right;
                case "Up": return PlayerKey.Up;
                case "Down": return PlayerKey.Down;
                case "XF86AudioRewind": return PlayerKey.Rewind;
                case "XF86AudioNext": case "XF86AudioForward": return PlayerKey.Forward;
                case "XF86NextChapter": return PlayerKey.NextEpisode;
                case "XF86PreviousChapter": case "XF86AudioPrev": return PlayerKey.PreviousEpisode;
                case "XF86Caption": case "XF86Subtitle": return PlayerKey.Subtitles;
                case "XF86Info": return PlayerKey.Info;
                default: return PlayerKey.None;
            }
        }
    }
}
