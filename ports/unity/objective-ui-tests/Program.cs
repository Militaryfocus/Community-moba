using S = Rubezh.Preview.JadeResponse.Phase;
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

var tap = new GuardianBrief.RouteTap();
Check(tap.End(4, 1, 180, false) == -1, "releasing a joystick or stray finger over a route does not select it");
Check(tap.Begin(4, 1, 180) && !tap.Begin(5, 0, 180) && tap.End(5, 1, 180, false) == -1 &&
      tap.End(4, 1, 180, false) == 1 && tap.End(4, 1, 180, false) == -1, "only the captured finger selects once");
Check(tap.Begin(4, 0, 180) && tap.End(4, 1, 180, false) == -1 &&
      tap.Begin(4, 0, 180) && tap.End(4, 0, 180, true) == -1,
      "dragging to another route or canceling keeps the choice open");
Check(tap.Begin(4, 0, 180) && tap.End(4, 0, 0, false) == -1 &&
      tap.Begin(4, 0, 180) && tap.End(4, 0, 300, false) == -1,
      "expired or replaced offers reject earlier taps");

Check(!MatchStory.ShowOpening(false, 0, 30, false) && MatchStory.ShowOpening(true, 0, 30, false) &&
      MatchStory.ShowOpening(true, 179, 30, false) && !MatchStory.ShowOpening(true, 180, 30, false),
      "story opening lasts six simulation seconds and never appears in regular 5v5");
Check(!MatchStory.ShowOpening(true, 5, 30, true) &&
      MatchStory.OutcomeKey(true, false, 0, 0) == "" &&
      MatchStory.OutcomeKey(false, true, 0, 0) == "",
      "story opening stops at end and no epilogue is invented before a completed story match");
Check(MatchStory.OutcomeKey(true, true, 0, 0) == "STORY_MATCH_WIN" &&
      MatchStory.OutcomeKey(true, true, 1, 0) == "STORY_MATCH_LOSE" &&
      MatchStory.OutcomeKey(true, true, 1, 1) == "STORY_MATCH_WIN" &&
      MatchStory.OutcomeKey(true, true, null, 0) == "STORY_MATCH_DRAW" &&
      MatchStory.OutcomeKey(true, true, 5, 0) == "",
      "authored epilogue follows the confirmed winner and local side");

foreach (int team in new[] {0,1})
foreach (string site in new[] {"lotus","vault"})
{
    var water=new JadeResponse();
    const uint rate=30;
    void Step(uint t, JadeResponse.Phase observation, JadeResponse.Phase expected)
    {
        var actual=water.Observe(team,t,observation,rate,out float age);
        if(actual!=expected || age<0f || age>=1f)
            throw new InvalidOperationException($"{team}/{site} tick {t} got {actual}, {age}. Expected {expected}.");
    }
    Step(1,S.Waiting,S.Waiting);
    Step(2,S.Rest,S.Arrival);
    Step(2,S.Rest,S.Arrival);
    Step(7,S.Rest,S.Arrival);
    Step(12,S.Rest,S.Arrival);
    Step(18,S.Rest,S.Arrival);
    Step(24,S.Rest,S.Rest);
    Step(25,S.Fight,S.Fight);
    Step(26,S.Danger,S.Danger);
    if(site=="lotus") Step(27,S.Returning,S.Returning);
    Step(28,S.Rest,S.Reset);
    Step(29,S.Fight,S.Fight);
    Step(30,S.Waiting,S.Departure);
    Step(31,S.Hidden,S.Hidden);
    Step(32,S.Rest,S.Rest);
    Step(33,S.Hidden,S.Hidden);
    Step(34,S.Waiting,S.Waiting);
    Step(45,S.Rest,S.Rest);
    Step(9,S.Waiting,S.Waiting);
    Check(water.Observe(1-team,10,S.Rest,rate,out _)==S.Rest,
        $"shore {site}, team {team}: arrival, danger, reset, departure, fog, discontinuity, rewind and side swap");
}
Check(JadeResponse.Broken(true,true,true,false) && !JadeResponse.Broken(false,true,true,false)
    && !JadeResponse.Broken(true,false,true,false) && !JadeResponse.Broken(true,true,false,false)
    && !JadeResponse.Broken(true,true,true,true),"guard break only on a witnessed transition of a live building");
