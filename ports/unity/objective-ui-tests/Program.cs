using Rubezh.Preview;
using P = Rubezh.Preview.GuardianBrief.Phase;

static void Check(bool value, string name)
{
    if (!value) throw new InvalidOperationException(name);
    Console.WriteLine("PASS: " + name);
}
Check(GuardianBrief.Resolve(false, 31, false, false, 0, false, false, false) == P.Countdown &&
      GuardianBrief.Resolve(false, 30, false, false, 0, false, false, false) == P.Soon &&
      !GuardianBrief.VisibleOnMap(false,31) && GuardianBrief.VisibleOnMap(false,30), "30-second notice and minimap cue agree");
Check(GuardianBrief.Resolve(true, 0, false, false, 0, false, false, false) == P.Available &&
      GuardianBrief.Resolve(true, 0, true, false, 0, false, false, false) == P.Danger, "live objective becomes a danger only during a local strike");
Check(GuardianBrief.Resolve(false, 180, false, true, 3, false, false, false) == P.Choose &&
      GuardianBrief.Resolve(false, 170, false, false, 3, false, false, false) == P.Push,
      "selection takes precedence over push copy");
Check(GuardianBrief.Resolve(false, 90, false, false, 0, true, true, false) == P.Banner &&
      GuardianBrief.Resolve(false, 95, false, false, 0, true, false, false) == P.Push &&
      GuardianBrief.Resolve(false, 89, false, false, 0, false, false, false) == P.Countdown,
      "last emitted wave continues to display and dying removes the hint");
Check(GuardianBrief.Resolve(false, 175, false, false, 0, false, false, true) == P.Rival,
      "opponent capture switches to defense hint");
Check(GuardianBrief.RouteKey(0, 2).EndsWith("_LEFT") && GuardianBrief.RouteKey(1, 2).EndsWith("_RIGHT") &&
      GuardianBrief.RouteKey(0, 1).EndsWith("_CENTER"), "buttons follow the authored two-lane layout");
