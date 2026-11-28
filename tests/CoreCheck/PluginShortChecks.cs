using Navi.Core;
using Navi.Core.Plugins.HomeAssistant;
using Navi.Core.Plugins.Jellyfin;
using Navi.Core.Plugins.Nintendo;
using Navi.Core.Plugins.Psn;
using Navi.Core.Plugins.SamsungTv;
using Navi.Core.Plugins.Spotify;
using static Check;

/// <summary>
/// Android's PluginStatus.short (8a414c0, ux review 2026-11-28 #12): a not-ready plugin names its state alone for a list
/// row (Profil) in core's <c>plugin.short.*</c> words; a ready one has none.
/// </summary>
static class PluginShortChecks
{
    static void Run()
    {
        PluginStatus Fresh(IPlugin p, AccountFakes.Host host = null) { p.Init(host ?? new AccountFakes.Host()); return p.Status(); }

        Eq(Strings.T("plugin.short.not_set_up"), Fresh(new HomeAssistantPlugin()).Short, "short: Home Assistant without an address");
        var ha = new AccountFakes.Host();
        ha.Settings("homeassistant")["url"] = "http://127.0.0.1:9";
        Eq(Strings.T("plugin.short.not_set_up"), Fresh(new HomeAssistantPlugin(), ha).Short, "short: Home Assistant without a token");
        Eq(Strings.T("plugin.short.not_set_up"), Fresh(new JellyfinPlugin()).Short, "short: Jellyfin without an address");
        var jf = new AccountFakes.Host();
        jf.Settings("jellyfin")["url"] = "http://127.0.0.1:9";
        Eq(Strings.T("plugin.short.not_connected"), Fresh(new JellyfinPlugin(), jf).Short, "short: Jellyfin not connected");
        Eq(Strings.T("plugin.short.not_set_up"), Fresh(new SpotifyPlugin()).Short, "short: Spotify without a client id");
        Eq(Strings.T("plugin.short.signed_out"), Fresh(new NintendoPlugin()).Short, "short: Nintendo signed out");
        Eq(Strings.T("plugin.short.signed_out"), Fresh(new PsnPlugin()).Short, "short: PlayStation without an NPSSO");
        Eq(Strings.T("plugin.short.not_paired"), Fresh(new SamsungTvPlugin()).Short, "short: Samsung not paired");
        var tv = new AccountFakes.Host();
        tv.Secrets["samsungtv.token"] = "token-test";
        Eq(Strings.T("samsungtv.status.short_keys_only"), Fresh(new SamsungTvPlugin(), tv).Short, "short: Samsung keys only");
        var ready = new AccountFakes.Host();
        ready.Settings("homeassistant")["url"] = "http://127.0.0.1:9";
        ready.Secrets["homeassistant.token"] = "token-test";
        var st = Fresh(new HomeAssistantPlugin(), ready);
        True(st.Ready && st.Short == null, "short: a ready plugin has none");
    }
}
