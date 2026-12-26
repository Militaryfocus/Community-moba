using System.Numerics;
using Rubezh.Preview;
using Rubezh.Simulation;

int count = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    count++;
}
bool Near(float a, float b) => MathF.Abs(a - b) < .001f;

var orbit = new HeroPreviewOrbit();
Check(!orbit.Begin(1, 200, 400, false), "Outside preview does not rotate");
Check(!orbit.Begin(1, 200, 0, true), "Zero width rejected");
Check(!orbit.Begin(1, float.NaN, 400, true), "Invalid input rejected");
Check(orbit.Begin(7, 100, 400, true) && orbit.Owns(7), "First touch owns preview");
Check(!orbit.Begin(8, 200, 400, true) && !orbit.Move(8, 500), "Second finger ignored");
Check(orbit.Move(7, 200) && Near(orbit.Yaw, 90), "Quarter turn");
Check(orbit.Move(7, 300) && Near(orbit.Yaw, 180), "Back view");
Check(orbit.Move(7, 400) && Near(orbit.Yaw, 270), "Opposite profile");
Check(orbit.Move(7, 500) && Near(orbit.Yaw, 0), "Unrestricted 360 degrees");
Check(orbit.Move(7, 400) && Near(orbit.Yaw, 270), "Reverse direction across zero");
orbit.End(8);
Check(orbit.Active, "Non-owner cannot end touch");
orbit.End(7);
Check(!orbit.Active && Near(orbit.Yaw, 270), "Release retains rotation");
Check(orbit.Begin(3, 10, 200, true) && orbit.Move(3, 60) && Near(orbit.Yaw, 0), "Next swipe continues the turn");
orbit.Cancel();
Check(!orbit.Active && !orbit.Move(3, 1000), "Canceled gesture cannot rotate");
Check(orbit.Begin(-2, 0, 400, true) && orbit.Move(-2, 1250) && Near(orbit.Yaw, 45), "Mouse and multiple turns");
orbit.Reset();
Check(!orbit.Active && Near(orbit.Yaw, 0), "Switching hero resets orientation");

// Verify all directions in the actual fixed-tick match movement, including
// the ±pi seam, and preserve the last facing after stick release.
var roster = Enumerable.Range(1, 10).Select(i =>
    new MatchMotion.HeroSpec(i, i <= 5 ? 0 : 1, (i - 1) % 5 - 2, 100f, 4f, .5f)).ToArray();
var motion = new MatchMotion(roster, Array.Empty<MapMotion.Circle>(), new Vector2(30, 30), .5f, 15, 2);
for (int i = 0; i < 72; i++)
{
    float angle = i * MathF.PI / 36f;
    var direction = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
    motion.Advance(new Dictionary<int, Vector2> { [1] = direction });
    var facing = motion.CopyHeroes()[0].Facing;
    Check(Vector2.Distance(direction, new Vector2(MathF.Cos(facing), MathF.Sin(facing))) < .001f,
        $"Match movement supports facing {i * 5} degrees");
}
var previous = motion.CopyHeroes()[0];
motion.Advance(new Dictionary<int, Vector2> { [1] = Vector2.Zero });
Check(Near(previous.Facing, motion.CopyHeroes()[0].Facing), "Releasing stick preserves facing");

var tiles = new HashSet<int>
{
    ArenaPresentation.Attack, ArenaPresentation.Recall, ArenaPresentation.Retribution
};
var kits = new[] { "ratibor", "granit", "iskra", "lada", "strizh", "mgla", "tikhon", "omela", "gorn" };
foreach (string id in kits)
{
    for (int slot = 1; slot <= 3; slot++)
    {
        int cell = ArenaPresentation.SkillIcon(id,slot);
        Check(cell >= 0 && cell < 32 && tiles.Add(cell), $"Unique icon for {id} {slot}");
    }
}
Check(ArenaPresentation.SkillIcon("no_kit",1)==-1 && ArenaPresentation.SkillIcon("granit",4)==-1, "Fallbacks");
Check(ArenaPresentation.TextureRow(0)==3 && ArenaPresentation.TextureRow(12)==0 &&
      ArenaPresentation.TextureRow(16)==3 && ArenaPresentation.TextureRow(30)==0, "Sheet orientation");
Check(ArenaPresentation.RemainingSlice(0,5)==0 && ArenaPresentation.RemainingSlice(10,5)==63 &&
      ArenaPresentation.RemainingSlice(5,10)==32 && ArenaPresentation.RemainingSlice(.001f,10)==1,
    "Cooldown endpoints and final partial frame");

var visual = new ArenaPresentation.Motion();
Check(!visual.Valid && !visual.Confirm(Vector2.One,3.13f,1,false), "First presentation snap");
Check(visual.Confirm(new Vector2(1.2f,1),-3.13f,2,true), "Walking between ticks");
Check(Near(visual.Sample(.5f,out float yaw).X,1.1f) && Near(MathF.Abs(yaw),MathF.PI), "Short arc across pi");
Check(Near(visual.Sample(-1f,out _).X,1f) && Near(visual.Sample(2f,out _).X,1.2f), "Never extrapolate");
visual.Clear();
Check(!visual.Valid,"Clear history in fog");
visual.Confirm(new Vector2(1.4f,1),.5f,3,true);
Check(Near(visual.Sample(.1f,out float revealedYaw).X,1.4f) && Near(revealedYaw,.5f), "No interpolation out of fog");
visual.Confirm(new Vector2(12,13),.8f,4,true);
Check(Near(visual.Sample(.1f,out _).X,12f), "Snap on teleport");
visual.Confirm(new Vector2(12.2f,13),.8f,7,true);
Check(Near(visual.Sample(.1f,out _).X,12.2f), "No invented path across a frame stall");
visual.Confirm(new Vector2(12.4f,13),.8f,8,false);
Check(Near(visual.Sample(.1f,out _).X,12.4f), "Death snap");
Console.WriteLine($"HERO_PREVIEW_360_OK {count} assertions");
