using System.Collections.Generic;
using Navi.Core;
using Navi.Core.Navigation;
using static Check;

/// <summary>The subpages' keys and the one setup rule (Android's RoutesTest, case by case).</summary>
static class RoutesChecks
{
    sealed class Fake : PluginBase
    {
        readonly SetupFlow flow;
        readonly IReadOnlyList<Field> fields;

        public Fake(string id, SetupFlow flow, IReadOnlyList<Field> fields = null) { Id = id; this.flow = flow; this.fields = fields ?? new Field[0]; }

        public override string Id { get; }
        public override string Name => Id;
        public override IReadOnlyList<Field> Fields => fields;
        public override PluginStatus Status() => new PluginStatus(true, "");
        public override SetupFlow Setup() => flow;
    }

    public static void Run()
    {
        // aGuidedFlowElseThePhonePageAtTheSection
        var withFlow = new Fake("jellyfin", ui => System.Threading.Tasks.Task.CompletedTask);
        var without = new Fake("homeassistant", null);
        True(withFlow.HasSetup, "routes: a flow is a setup");
        True(!without.HasSetup, "routes: no flow, no setup");
        Eq("setup:jellyfin", Routes.Setup(withFlow), "routes: the guided flow");
        Eq("phone:homeassistant", Routes.Setup(without), "routes: else the phone page at its section");

        // aServiceWithNothingToSetUpOffersNoRoute
        var withFields = new Fake("homeassistant", null, new[] { new Field("url", "Address") });
        var nothing = new Fake("cec", null);
        Eq("setup:jellyfin", Routes.SetupOrNull(withFlow), "routes: OK offered for a flow");
        Eq("phone:homeassistant", Routes.SetupOrNull(withFields), "routes: OK offered for phone steps");
        Eq(null, Routes.SetupOrNull(nothing), "routes: nothing to set up, no route");

        // keysAndTheirReading
        Eq("phone", Routes.PhoneAt(), "routes: the phone page");
        Eq("phone", Routes.PhoneAt(""), "routes: the phone page without a section");
        Eq("phone:home", Routes.PhoneAt("home"), "routes: the phone page at a section");
        Eq("pair:Ab-9", Routes.Pair("Ab-9"), "routes: a pairing request");
        Eq(new Routes.Route.Setup("spotify"), Routes.Parse(Routes.Flow("spotify")), "routes: parse a flow");
        Eq(new Routes.Route.Phone("home"), Routes.Parse("phone:home"), "routes: parse a phone section");
        Eq(new Routes.Route.PairRequest("Ab-9"), Routes.Parse("pair:Ab-9"), "routes: parse a pairing");
        Eq(new Routes.Route.Page(Routes.Phone), Routes.Parse("phone"), "routes: parse the phone page");
        Eq(new Routes.Route.Page("watch"), Routes.Parse("watch"), "routes: parse a destination");
        True(!new Routes.Route.Page("x").Equals(new Routes.Route.Setup("x")), "routes: kinds differ");
    }
}
