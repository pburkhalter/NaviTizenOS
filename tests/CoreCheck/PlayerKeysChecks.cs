using System.Linq;
using Navi.Core.Api;
using Navi.Core.Player;
using static Check;

/// <summary>
/// The player's keys (review 2026-11-28: `/keys` play_pause, next and previous only showed the chrome, fast_forward played
/// the next episode): every key the API sends by name reaches a player handler, with Samsung's names meaning what the
/// remote's buttons say; X11's names stay as a keyboard's.
/// </summary>
static class PlayerKeysChecks
{
    static void Run()
    {
        foreach (var k in ApiArgs.Keys.Where(k => k.Key != "menu")) // "menu" is Navi's Start, never sent to the player
            True(PlayerKeys.Of(k.Value) != PlayerKey.None, "the API's key " + k.Key + " (" + k.Value + ") reaches a player handler");
        string Sent(string name) => ApiArgs.Keys.First(k => k.Key == name).Value;
        Eq(PlayerKey.TogglePause, PlayerKeys.Of(Sent("play_pause")), "play_pause toggles");
        Eq(PlayerKey.Forward, PlayerKeys.Of(Sent("fast_forward")), "fast_forward goes on by 30 s (not the next episode)");
        Eq(PlayerKey.Rewind, PlayerKeys.Of(Sent("rewind")), "rewind goes back");
        Eq(PlayerKey.NextEpisode, PlayerKeys.Of(Sent("next")), "next: the next episode");
        Eq(PlayerKey.PreviousEpisode, PlayerKeys.Of(Sent("previous")), "previous: the previous episode");
        Eq(PlayerKey.Subtitles, PlayerKeys.Of(Sent("captions")), "captions: the subtitles");
        Eq(PlayerKey.Info, PlayerKeys.Of(Sent("info")), "info: the Info panel");
        Eq(PlayerKey.Back, PlayerKeys.Of(Sent("back")), "back");
        Eq(PlayerKey.Ok, PlayerKeys.Of(Sent("ok")), "ok");
        // A keyboard's X11 names.
        Eq(PlayerKey.TogglePause, PlayerKeys.Of("XF86AudioPlayPause"), "X11 play/pause");
        Eq(PlayerKey.TogglePause, PlayerKeys.Of("space"), "space");
        Eq(PlayerKey.Forward, PlayerKeys.Of("XF86AudioForward"), "X11 forward");
        Eq(PlayerKey.PreviousEpisode, PlayerKeys.Of("XF86AudioPrev"), "X11 previous track");
        Eq(PlayerKey.Back, PlayerKeys.Of("Escape"), "Escape is Back");
        Eq(PlayerKey.None, PlayerKeys.Of("XF86AudioRaiseVolume"), "the volume is not the player's");
    }
}
