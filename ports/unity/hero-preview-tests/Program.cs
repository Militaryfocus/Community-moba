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

var button = new ArenaPresentation.AttackPointer();
Check(!button.Begin(3,false) && !button.Active,"No attack when entering from outside");
Check(button.Begin(5,true) && button.Owns(5) && !button.Begin(6,true),"One attack owner");
button.End(6);
Check(button.Active,"A second finger cannot release the basic attack");
button.End(5);
Check(!button.Active && button.Begin(0,true),"Release and reuse touch id zero");
button.Reset();
Check(!button.Active,"Lost focus clears the attack owner");

var inputWindow = new ArenaPresentation.SkillBuffer();
var point12 = new Vector2(.21f,-.53f);
Check(!inputWindow.Begin(2,point12,20,1.0,5f/30f)&&!inputWindow.Begin(0,null,20,1.0,0f),
    "No early buffered command or invalid slot");
Check(inputWindow.Begin(2,point12,20,1.0,4f/30f),"Final four ticks are eligible");
Check(inputWindow.Poll(20,1.0,4f/30f,false,false,out _)==0 && inputWindow.Slot==2,
    "Cooldown cannot be skipped");
Check(inputWindow.Poll(22,1.07,2f/30f,false,false,out _)==0,"Two ticks cannot fire early");
Check(inputWindow.Poll(23,1.10,1f/30f,false,false,out var saved12)==2 && saved12==point12,
    "Hand off original direction for the next legal tick");
Check(inputWindow.Poll(24,1.13,0f,false,false,out _)==0,"No double cast");
inputWindow.Begin(1,null,40,2.0,0f);
Check(inputWindow.Poll(40,2.0,0f,true,false,out _)==0 &&
    inputWindow.Poll(42,2.07,0f,false,false,out var tap12)==1 && !tap12.HasValue,
    "A brief cast lock defers a tap without inventing an aim");
inputWindow.Begin(2,point12,60,3.0,0f);
Check(inputWindow.Poll(60,3.0,0f,false,true,out _)==0&&inputWindow.Slot==0,
    "Stun, taunt, recall or death cancels pending input");
inputWindow.Begin(2,point12,70,4.0,0f);
Check(inputWindow.Poll(71,4.5,0f,false,false,out _)==0,"No delayed cast after an application stall");
inputWindow.Begin(2,point12,80,5.0,0f);
Check(inputWindow.Poll(85,5.17,0f,false,false,out _)==0,"Never queued past four ticks");
inputWindow.Begin(3,null,90,6.0,0f);inputWindow.Cancel();
Check(inputWindow.Slot==0,"Cancel zone clears the buffer");

var pose12=new ArenaPresentation.StrikePose();
pose12.Start(30,MathF.PI*.5f,false);
Check(Near(pose12.Heading(31,0f),MathF.PI*.5f),"Hero faces the actual impact when moving away");
Check(pose12.Heading(36,0f)>0f&&pose12.Heading(36,0f)<MathF.PI*.5f&&Near(pose12.Heading(37,0f),0f),
    "Ease back to locomotion with no direction drift");
pose12.Start(40,3.12f,true);
Check(MathF.Abs(pose12.Heading(47,-3.12f)+3.12f)<.05f,"Shortest arc across the angle wrap");
pose12.Clear();
Check(Near(pose12.Heading(41,.2f),.2f),"No prior bearing after hidden or dead");
var outline=ArenaPresentation.RangeShape();
Check(outline.Points.Length==192&&outline.Indices.Length==576&&
    outline.Indices.All(i=>i>=0&&i<outline.Points.Length),"Closed bounded range mesh");
for(int i=0;i<96;i++)
{
    int prev=i*2;
    int next=(prev+2)%192;
    Check(Near(outline.Points[prev].Length(),1f)&&outline.Points[prev+1].Length()<1f&&
        outline.Indices[6*i+1]==next&&outline.Indices[6*i+5]==next+1,"Outer edge stays on the combat radius");
}
var warm12=new ArenaPresentation.WaveWarmup();
Check(!warm12.ShouldPrepare(0,300,0,10,.033f)&&!warm12.ShouldPrepare(30,300,0,10,.12f),
    "No extra instantiation during initial load or a slow frame");
int ready12=0;
uint previous12=0;
for(uint tick=30;tick<300;tick++)
{
    if(!warm12.ShouldPrepare(tick,300,ready12,10,.033f))continue;
    Check(tick-previous12>=5,"Pool creation is spread across frames");
    ready12++;previous12=tick;
}
Check(ready12==10&&!warm12.ShouldPrepare(300,300,0,10,.033f),"Full opening wave and stop on spawn");
Check(!warm12.ShouldPrepare(360,500,12,1000,.033f),"Fixed warm-up cap");

foreach(bool lord13 in new[]{true,false})
{
    float enter=ArenaPresentation.CreepBoundsSize(lord13,false)*.5f;
    float leave=ArenaPresentation.CreepBoundsSize(lord13,true)*.5f;
    Check(enter>=(lord13?4f:2f)&&Near(leave-enter,1f),"Camera apron and hysteresis");
}

// Simulated frame arrivals only. These are policy tests, not device FPS.
foreach(int cap in new[]{30,45,60,90,120})
{
    var steady=new MobileRenderBudget.Governor();
    for(int frame=0;frame<cap*8;frame++)
        steady.Observe(frame% (cap*3)==cap ? .24f : 1f/cap,true,cap);
    Check(steady.Level==0&&!steady.ReducedSurface,"An isolated long frame must not lower quality at "+cap);

    var held=new MobileRenderBudget.Governor();
    int actual=cap*3/4;
    for(int frame=0;frame<=actual*3;frame++)held.Observe(1f/actual,false,cap);
    Check(held.ReducedSurface&&held.Level==0,"Safe material reduction while aiming at "+cap);
    Check(held.Pending==(cap==30),"Moderate shortfall gives shading a full trial at "+cap);
    for(int frame=0;frame<=actual*3;frame++)held.Observe(1f/actual,false,cap);
    Check(held.Pending&&held.Level==0,"No resize with an active pointer at "+cap);
    Check(held.Observe(1f/actual,true,cap)&&held.Cap==600,"Deferred downgrade on release at "+cap);

    var recovered=new MobileRenderBudget.Governor();
    for(int frame=0;frame<actual*7;frame++)recovered.Observe(1f/actual,false,cap);
    for(int frame=0;frame<cap*7;frame++)recovered.Observe(1f/cap,false,cap);
    Check(!recovered.Observe(1f/cap,true,cap)&&!recovered.Pending&&recovered.Cap==720,
        "A recovered phone cancels a stale resize at "+cap);
}
var reset13=new MobileRenderBudget.Governor();
for(int i=0;i<70;i++)reset13.Observe(.05f,false,60);
Check(reset13.Pending&&!reset13.Observe(.05f,true,30)&&!reset13.Pending,"Display mode changes discard old pressure");
foreach(float dt in new[]{float.NaN,float.PositiveInfinity,.5f,-1f,0f})
{
    for(int i=0;i<70;i++)reset13.Observe(.05f,false,30);
    Check(reset13.Pending&&!reset13.Observe(dt,true,30)&&!reset13.Pending&&reset13.Level==0,
        "Suspension or invalid timing clears any pending resize");
}

var pressure17=new MobileRenderBudget.Governor();
var critical17=new MobileRenderBudget.Governor();
Check(!critical17.RespondToPressure(4,false,false)&&critical17.RespondToPressure(2,false,true)
    &&critical17.Cap==540&&!critical17.Pending,"Critical pressure during a gesture takes only one resize");
Check(!pressure17.RespondToPressure(2,false,true)&&!pressure17.ReducedSurface,"Moderate thermal state retains normal effects");
Check(!pressure17.RespondToPressure(3,false,false)&&pressure17.Pending&&pressure17.ReducedSurface&&pressure17.Level==0,
    "Thermal pressure removes optional effects without moving the active controls");
Check(pressure17.RespondToPressure(3,false,true)&&pressure17.Cap==600,"First safe frame takes one step");
Check(!pressure17.RespondToPressure(3,false,true),"A sustained severe reading does not repeatedly shrink the screen");
Check(pressure17.RespondToPressure(4,false,true)&&pressure17.Cap==540,"Critical pressure allows a further step");
Check(!pressure17.RespondToPressure(5,true,true)&&pressure17.Cap==540,"System pressure respects the resolution floor");
var memory17=new MobileRenderBudget.Governor();
Check(!memory17.RespondToPressure(-1,true,false)&&memory17.RespondToPressure(-1,false,true)&&memory17.Cap==600,
    "A one-shot memory callback survives until gesture end, even without thermal sensors");
var metrics17=new DevicePerformanceReport{version="17"};
Check(metrics17.Summary().Contains("status max (0-6) n/a"),"Missing hardware readings are not reported as zero heat");
foreach(int invalid in new[]{-1,7,100})metrics17.NoteThermal(invalid);
Check(metrics17.thermalSamples==0,"Invalid platform diagnostics ignored");
metrics17.NoteThermal(1);metrics17.NoteThermal(3);metrics17.NoteThermal(2);metrics17.NoteMemoryPressure();
foreach(var frame in new[]{(5,5,false,19d),(5,2,true,23d),(3,3,true,20d),(4,5,true,60d),(5,5,true,25d)})
{
    metrics17.Frame(frame.Item4,false);
    metrics17.FightFrame(frame.Item4,frame.Item1,frame.Item2,frame.Item3);
}
Check(metrics17.ValidFor("17")&&metrics17.fightFrames==3&&metrics17.fightMs==105&&metrics17.fullFightFrames==1&&
    metrics17.fullFightMs==25&&metrics17.fightSlowFrames==1&&metrics17.fightWorstMs==60,
    "Only recent visible damage contributes to the crowd and full 5v5 counters");
Check(metrics17.thermalPeak==3&&metrics17.thermalSamples==3&&metrics17.memoryWarnings==1&&metrics17.Summary().Contains("FPS 40.00"),
    "Device summary distinguishes a full fight and peak thermal state");
metrics17.fullFightFrames=4;
Check(!metrics17.ValidFor("17"),"Corrupt fight totals cannot be restored");
Console.WriteLine($"HERO_PREVIEW_360_OK {count} assertions");
