using Jade=Rubezh.EditorTools.JadeCartography;
using System.Numerics;
using Rubezh.Preview;
using Rubezh.Simulation;
using BadgeSlot=Rubezh.Preview.ArenaPresentation.HeroBars.BadgeSlot;

int count = 0;
void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    count++;
}
HeroCatalogChecks.Run(Check);
MasteryChecks.Run(Check);
EpochReviewChecks.Run(Check);
RiftOcclusionChecks.Run(Check);
ArenaArtChecks.Run(Check);
ArenaSkillLightChecks.Run(Check);
WildlifeChecks.Run(Check);
LegendCycleChecks.Run(Check);
LegendMagicChecks.Run(Check);
LegendChecks.Run(Check);
void CheckExhibition()
{
    var locations=new[]{"ratibor,veya,tikhon","asteria,iskra,mgla,klin","lada,strizh,omela","granit,gorn"};
    for(int i=0;i<locations.Length;i++)
        foreach(string hero in locations[i].Split(','))
            Check((int)HeroCatalog.Court(hero)==i && HeroCatalog.Portrait(hero)>=0,"Sky assignment "+hero);
    for(int local=0;local<2;local++)
    {
        foreach(int? winner in new int?[]{null,0,1})
        foreach(bool observing in new[]{false,true})
        {
            int tile=MatchConclusion.Medal(MatchConclusion.Outcome(winner,local,observing));
            Check(tile==(winner==null ? 2 : observing||winner==local ? 0 : 1),"Wrong medal for view");
        }
    }
}
CheckExhibition();
void CheckHighDefinition()
{
    var claimed=new HashSet<int>();
    void Own(int icon)
    {
        Check(icon>=0 && icon<ArenaPresentation.IconCount && claimed.Add(icon),"Missing or shared painting "+icon);
        Check(ArenaPresentation.TextureRow(icon)==3-icon%16/4,"Bad row "+icon);
    }
    foreach(string hero in new[]{"iskra","granit","lada","strizh","mgla","tikhon","omela","gorn","ratibor","veya","klin","asteria"})
        for(int i=1;i<=3;i++)Own(ArenaPresentation.SkillIcon(hero,i));
    for(int id=1;id<=9;id++)Own(ArenaPresentation.EquipmentIcon(id));
    for(int i=0;i<12;i++)Own(ArenaPresentation.SpellIcon(i));
    for(int i=0;i<7;i++)Own(ArenaPresentation.PlanIcon(2,i));
    for(int row=3;row<=5;row++)
        for(int i=0;i<3;i++)Own(ArenaPresentation.PlanIcon(row,i));
    Own(ArenaPresentation.RecoveryIcon);
    Own(ArenaPresentation.VeilIcon);
    Own(ArenaPresentation.Attack);
    Own(ArenaPresentation.Recall);
    Check(claimed.Count==77 && ArenaPresentation.PlanIcon(1,0)==-1 &&
        ArenaPresentation.PlanIcon(1,11)==61 && ArenaPresentation.SpellIcon(0)==50 &&
        ArenaPresentation.EquipmentIcon(0)==-1,"Auto avoids forest icon and empty inventory has no art");
    Check(MobileRenderBudget.Available(1080,898)==720 &&
        MobileRenderBudget.Available(-1,1080)==720 &&
        MobileRenderBudget.Next(900,1080)==1080 &&
        MobileRenderBudget.Next(900,960)==600,"Device-limited profile cycle");
    var floor=new MobileRenderBudget.Governor(MobileRenderBudget.Available(720,540));
    for(int i=0;i<120;i++)floor.Observe(1f/30,true);
    Check(floor.Cap==540 && !floor.ReducedSurface,"Stable native 540p retains surface detail");
    bool resized=false;
    for(int i=0;i<180;i++)resized|=floor.Observe(.05f,i>=90);
    Check(floor.ReducedSurface && !floor.Pending && !resized && floor.Cap==540 &&
        floor.Level==0,"Sustained low FPS at native 540p reduces only surface detail");
    Check(!floor.RespondToPressure(4,true,true) && floor.Cap==540,
        "Thermal and memory pressure never step below the floor");
    foreach(int cap in new[]{600,720,900,1080})
    {
        var g=new MobileRenderBudget.Governor(cap);
        Check(g.Cap==cap,"Requested cap");
        for(int i=0;i<80;i++) Check(!g.Observe(.05f,false),"Do not resize during a drag");
        Check(g.Observe(.05f,true) && g.Cap<cap,"Fall back once the touch has ended");
        for(int i=0;i<300;i++)g.Observe(.05f,true);
        Check(g.Cap==540,"HD fallback reaches safety tier");
        g=new MobileRenderBudget.Governor(cap);
        Check(!g.RespondToPressure(4,false,false) && g.Cap==cap,"Thermal pressure respects touch");
        Check(g.RespondToPressure(0,false,true) && g.Cap==540,"Critical thermal pressure skips HD tiers");
        var size=MobileRenderBudget.CappedResolution(2400,1080,cap);
        Check(size.Height==cap && Math.Abs(size.Width-cap*2400d/1080)<.51,"Preserve aspect");
    }
}
CheckHighDefinition();
FightLayoutChecks.Run(Check);
ConclusionChecks.Run(Check);

{
    int savedProfile = 3;
    void SaveProfile(int value) => savedProfile = value;
    int ReloadLobby() => BotProfileSession.Restore(savedProfile, 6, 8);
    BotProfileSession.Reset();
    Check(ReloadLobby() == 3 && BotProfileSession.Restore(7, 6, 7) == 0, "Never load a trial from disk");
    BotProfileSession.Apply(7, 6, SaveProfile);
    Check(savedProfile == 3 && ReloadLobby() == 7 && ReloadLobby() == 7, "Trial survives scene reloads only in memory");
    Check(BotProfileSession.Restore(savedProfile, 6, 6) == 3, "Missing trial falls back safely");
    BotProfileSession.Reset();
    Check(ReloadLobby() == 3, "App restart restores original preference");
    BotProfileSession.Apply(7, 6, SaveProfile);
    BotProfileSession.Apply(8, 6, SaveProfile);
    Check(savedProfile == 3 && ReloadLobby() == 8, "Switching trials must preserve the regular setting");
    Check(BotProfileSession.Restore(savedProfile, 6, 7) == 3, "Missing squad profile");
    BotProfileSession.Reset();
    Check(ReloadLobby() == 3, "Squad cleared on restart");
    BotProfileSession.Apply(8, 6, SaveProfile);
    BotProfileSession.Apply(6, 6, SaveProfile);
    Check(savedProfile == 6 && ReloadLobby() == 6, "Explicit regular selection ends trial");
}

bool Near(float a, float b) => MathF.Abs(a - b) < .001f;

// A visible camera subject only presses its own ellipse. Test both
// orientations, the boundary and a seek out of cover with no elapsed time.
foreach(var (rx,rz) in new[]{(1.15f,2.88f),(2.88f,1.15f),(1f,2.54f),(2.45f,1.08f)})
{
    float Pressure(float x,float z,bool visible=true)=>
        ArenaPresentation.BrushPressure(x*rx,z*rz,rx,rz,visible);
    Check(Pressure(0,0)==1f && Pressure(0,0,false)==0f,"Hidden subject must immediately release cover");
    Check(Pressure(1,0)==0f && Pressure(0,-1)==0f && Pressure(.8f,.8f)==0f,
        "Pressure stops at the ellipse rather than its bounding box");
    float half=1f-.12f/Math.Min(rx,rz);
    Check(Near(Pressure(half,0),.5f) && Near(Pressure(0,-half),.5f),"Brush pressure eases across the rim");
    float lastPressure=1f;
    for(int k=0;k<=50;k++)
    {
        float u=k*.022f;
        float p=Pressure(.6f*u,-.8f*u);
        Check(p>=0f && p<=lastPressure && Near(p,Pressure(-.6f*u,.8f*u)),"Continuous mirrored grass depression");
        lastPressure=p;
    }
}
Check(ArenaPresentation.BrushPressure(float.NaN,0,1,1,true)==0f &&
    ArenaPresentation.BrushPressure(0,0,0,1,true)==0f,"Invalid brush input stays neutral");
// A projected snapshot can contain allied and hostile heroes with unrelated
// combat bits. Only the living seat can consume its personal brush cue.
for(int flags=0;flags<32;flags++)
{
    bool expected=flags%4==3;
    Check(ArenaPresentation.ProjectedVeil(6,1,6,1,flags,4)==expected,"Alive concealed local hero");
    Check(!ArenaPresentation.ProjectedVeil(6,1,6,0,flags,4),"Never veil the opposing team");
    Check(!ArenaPresentation.ProjectedVeil(6,1,7,1,flags,4),"Never veil another seat");
    Check(!ArenaPresentation.ProjectedVeil(6,1,6,1,flags,0),"Dead subject releases its veil");
}

foreach(float density in new[]{.7f,1f,1.5f,2.4f})
{
    Vector2 At(float r) => ArenaPresentation.StickInput(new Vector2(.6f,-.8f)*(density*r),density);
    Check(At(0)==Vector2.Zero && At(3.9f)==Vector2.Zero,"Finger drift stays at rest");
    Check(Near(At(26).Length(),.5f),"Half travel after the dead zone");
    Check(Near(At(48).Length(),1f)&&Near(At(48).X,.6f)&&Near(At(48).Y,-.8f),"Full travel matches HUD");
    Check(Vector2.Distance(At(48),At(120))<.0001f,"Drag outside ring retains heading and speed");
}
Check(ArenaPresentation.StickInput(Vector2.UnitX,0)==Vector2.Zero &&
    ArenaPresentation.StickInput(new Vector2(float.NaN,2),1)==Vector2.Zero,"Invalid stick input");

foreach(float scale in new[]{.5f,.7f,1f,1.5f,2f,2.4f})
{
    Vector2 Drag(float px)=>ArenaPresentation.SkillDrag(new Vector2(px*scale,0),scale,Vector2.UnitX,Vector2.UnitY);
    Check(Drag(7.99f)==Vector2.Zero && Near(Drag(8f).X,8f/95f),"Tap and drag boundary");
    Check(Near(Drag(9f).X,9f/95f),"Short directed drag is not an automatic tap");
    Check(Near(Drag(47.5f).X*7f,3.5f),"Lada and Mgla half-range drag");
    Check(Near(Drag(95f).X,1f)&&Near(Drag(-123f).X,-1f),"Clamp aim distance");
    var rotated=ArenaPresentation.SkillDrag(new Vector2(57,76)*scale,scale,Vector2.UnitY,-Vector2.UnitX);
    Check(Vector2.Distance(rotated,new Vector2(-.8f,.6f))<.0001f,"Camera-relative diagonal aim");
    foreach(float start in new[]{46.5f,67f,87f,107f})
    foreach(bool mirror in new[]{false,true})
    foreach(int degrees in Enumerable.Range(0,8).Select(x=>x*45))
    {
        float a=degrees*MathF.PI/180;
        var dir=new Vector2(MathF.Cos(a),MathF.Sin(a));
        var origin=new Vector2(mirror?278:1002,start);
        float travel=dir.Y<0?Math.Min(95,start/-dir.Y):95;
        foreach(float fraction in new[]{.5f,1f})
        {
            var drag=ArenaPresentation.SkillDrag(dir*(fraction*scale*travel),scale,Vector2.UnitX,Vector2.UnitY,
                origin*scale,new Vector2(1280,720)*scale);
            Check(Vector2.Distance(drag,dir*fraction)<.0001f,"Safe-edge partial and full dashes");
        }
    }
    Check(ArenaPresentation.ReleasedAim(true,Drag(0),true,Vector2.UnitY)==Vector2.UnitY,"Roll follows stick");
    Check(ArenaPresentation.ReleasedAim(true,Drag(95),true,Vector2.UnitY)==Vector2.UnitX,"Manual roll wins");
    Check(ArenaPresentation.ReleasedAim(true,Drag(0),false,Vector2.UnitY)==null,"Auto-aim uses the server");
    Check(ArenaPresentation.ReleasedAim(false,Drag(95),false,Vector2.UnitY)==null,"Self cast ignores movement");
}

// All paths paint from the first touch. Mirroring changes only the resting
// location. The base is deliberately softer than the moving thumb.
foreach(float safeWidth in new[]{960f,1280f,1440f,1548f,1680f})
{
    var idleLeft=ArenaPresentation.StickCenter(Vector2.Zero,safeWidth,false,false);
    var idleRight=ArenaPresentation.StickCenter(new Vector2(70,80),safeWidth,false,true);
    Check(Near(idleLeft.X+idleRight.X,safeWidth) && idleLeft.Y==idleRight.Y,"Academy mirror at rest");
    Check(Math.Min(idleLeft.X,720-idleLeft.Y)>=ArenaPresentation.StickPlate*.5f,"Idle disc fits safe area");
    foreach(bool mirror in new[]{true,false})
    {
        var tap=new Vector2(317,517);
        Check(ArenaPresentation.StickCenter(tap,safeWidth,true,mirror)==tap,"Floating touch anchor");
        foreach(float x in new[]{-4f,safeWidth+4f})
        foreach(float y in new[]{0f,731f})
        {
            var p=ArenaPresentation.StickCenter(new Vector2(x,y),safeWidth,true,mirror);
            float margin=Math.Max(ArenaPresentation.StickPlate*.5f,ArenaPresentation.StickRadius+ArenaPresentation.StickThumb*.5f);
            Check(p.X>=margin && p.X<=safeWidth-margin && p.Y>=margin && p.Y<=720-margin,
                "Plate and full thumb travel remain visible at safe-area edges");
        }
    }
}
Check(ArenaPresentation.StickCenter(Vector2.Zero,0f,true,false)==Vector2.Zero,"No area");
// Home artwork uses top-left drawing coordinates and Unity bottom-up storage.
// Check every icon, the four press states and the opaque modal background.
{
    var art=Rubezh.EditorTools.HomeArtwork.Bake();
    Check(art.Length==1024*512*4,"Home atlas size");
    int Offset(int x,int y)=>((511-y)*1024+x)*4;
    var masks=new HashSet<string>();
    for(int icon=0;icon<8;icon++)
    {
        int opaque=0, border=0;
        var mask=new char[128*128];
        for(int y=0;y<128;y++)
        for(int x=0;x<128;x++)
        {
            byte alpha=art[Offset(512+128*(icon%4)+x,128*(icon/4)+y)+3];
            if(x==0 || x==127 || y==0 || y==127)border+=alpha;
            if(alpha>=128){opaque++;mask[y*128+x]='1';}
        }
        Check(opaque>1000&&opaque<12000&&border==0&&masks.Add(new string(mask)),
            "Distinct, padded menu icon "+icon);
    }
    for(int row=0;row<4;row++)
    {
        int p=Offset(256,64+row*128);
        Check(art[p+3]>235&&art[Offset(0,128*row)+3]==0,"Menu button rim");
        Check((art[p]>art[p+2])==(row==0||row==3),"Only the main battle action uses gold");
    }
    Check(art[Offset(768,384)+3]>235,"Modes and settings window background");
    var signs=Rubezh.EditorTools.HomeArtwork.BakeSigns();
    Check(signs.Length==320*320*4,"Menu role and mode sheet dimensions");
    masks.Clear();
    for(int icon=0;icon<16;icon++)
    {
        int opaque=0,border=0;
        var mask=new char[80*80];
        for(int y=0;y<80;y++)
        for(int x=0;x<80;x++)
        {
            byte alpha=signs[((319-80*(icon/4)-y)*320+80*(icon%4)+x)*4+3];
            if(x<3||x>76||y<3||y>76)border+=alpha;
            if(alpha>=128){opaque++;mask[y*80+x]='1';}
        }
        Check(opaque>530 && opaque<3650 && border==0 && masks.Add(new string(mask)),
            "Distinct, padded role and mode icon "+icon);
    }
}

var enamel=Rubezh.EditorTools.JadeEnamel.Bake();
Check(enamel.Length==1024*512*4,"No additional HUD texture");
int HudAlpha(int x,int y)=>enamel[((511-y)*1024+x)*4+3];
double MeanOpacity(int x,int y,int w,int h)
{
    int total=0;
    for(int row=y;row<y+h;row++)
        for(int col=x;col<x+w;col++)total+=HudAlpha(col,row);
    return total/(255.0*w*h);
}
Check(MeanOpacity(576,0,192,192) is >.07 and <.20,"Translucent movement disc");
Check(MeanOpacity(768,0,192,192) is >.35 and <.60 && HudAlpha(864,96)>190,"Readable jade thumb");
Check(MeanOpacity(768,256,128,64) is >.08 and <.26 && HudAlpha(886,287)>170,"Soft directional wake");
Check(HudAlpha(992,32)>160 && HudAlpha(960,0)==0 && HudAlpha(1023,63)==0,"Guard badge in the free atlas corner");

// Six independent silhouettes must also work without colour cues. Do not
// bleed a bright edge into the thumb or another tile at reduced scale.
var statusShapes=new HashSet<string>();
for(int tile=-1;tile<5;tile++)
{
    int size=tile<0?64:32, left=tile<0?960:960+32*(tile%2), top=tile<0?0:64+32*(tile/2);
    int bright=0,edge=0;
    var shape=new char[size*size];
    for(int y=0;y<size;y++)
    for(int x=0;x<size;x++)
    {
        int at=((511-top-y)*1024+left+x)*4;
        if(x==0 || x==size-1 || y==0 || y==size-1)edge+=enamel[at+3];
        if(enamel[at+3]>127 && enamel[at]+enamel[at+1]+enamel[at+2]>320)
        {
            shape[y*size+x]='1';
            bright++;
        }
    }
    Check(edge==0 && bright>size*size/10 && bright<size*size*3/4,"Contrasting status icon with a clear border");
    Check(statusShapes.Add(new string(shape)),"Distinct status silhouette");
}

void CheckGranit()
{
    Vector3 lower=default,upper=default;
    int last=int.MaxValue;
    var required=new[]{"Chest","Hips","Head","Hand.R","Hand.L","Foot.L","Foot.R"};
    for(int lod=0;lod<4;lod++)
    {
        var m=new Rubezh.EditorTools.GranitForge(lod);
        var repeat=new Rubezh.EditorTools.GranitForge(lod);
        Check(m.Positions.SequenceEqual(repeat.Positions) && m.Paint.SequenceEqual(repeat.Paint) &&
              m.Triangles.SequenceEqual(repeat.Triangles) && m.Joints.SequenceEqual(repeat.Joints),
              "Identical Granit geometry, paint and joint order on repeat build "+lod);
        int n=m.Positions.Count, faces=m.Triangles.Count/3;
        Check(faces<last && faces>=new[]{20000,10000,4000,1500}[lod] &&
              faces<=new[]{35000,18000,8000,3000}[lod],"Granit triangle budget "+lod);
        last=faces;
        Check(n>0 && n<65536 && m.Paint.Count==n && m.Joints.Count==n &&
              required.All(m.Joints.Contains),"All Granit armour parts are bound");
        Check(m.Paint.Any(c=>(c&255)==255) && m.Paint.Any(c=>(c&255)<32),"Light and fabric");
        Check(m.Triangles.Count%3==0 && m.Triangles.All(k=>k>=0 && k<n) &&
              m.Triangles.Distinct().Count()==n,"Complete Granit triangles");
        Check(m.Triangles.Chunk(3).All(t=>{
            var a=m.Positions[t[0]];
            return m.Joints[t[0]]==m.Joints[t[1]] && m.Joints[t[0]]==m.Joints[t[2]] &&
                Vector3.Cross(m.Positions[t[1]]-a,m.Positions[t[2]]-a).LengthSquared()>1e-14f;
        }),"Non-degenerate rigid plates at LOD "+lod);
        var min=m.Positions.Aggregate(Vector3.Min);
        var max=m.Positions.Aggregate(Vector3.Max);
        if(lod==0){lower=min;upper=max;}
        Check(MathF.Abs(min.Y)<.02f && max.Y-min.Y is >1.6f and <1.9f &&
              Vector3.Distance(min,lower)<.18f && Vector3.Distance(max,upper)<.18f,"Granit silhouette at LOD "+lod);
    }
}
HeroDynamicsChecks.Run();
CheckGranit();
Check(ArenaPresentation.GranitFallLift(.48f)==0f && Near(ArenaPresentation.GranitFallLift(1f),.159f),
    "Granit fall starts unshifted and holds the last key");
foreach(var (key,lowest) in new[]{(24,-.008f),(26,-.056f),(30,-.080f),(32,-.113f),(34,-.141f),(43,-.167f)})
    Check(.02f+1.25f*(lowest+ArenaPresentation.GranitFallLift(key/47f))>=0f,"Granit floor at key "+key);

Check(ArenaPresentation.RecallPhase(51,261,210)==0f &&
    Near(ArenaPresentation.RecallPhase(156,261,210),.5f),"Recall channel uses confirmed ticks");
Check(ArenaPresentation.RecallPhase(261,261,210)<0 &&
    ArenaPresentation.RecallPhase(52,0,210)<0 && ArenaPresentation.RecallPhase(50,261,210)<0 &&
    ArenaPresentation.RecallPhase(51,261,0)<0,"Completed, interrupted or invalid recall has no pose");
Check(ArenaPresentation.RecallPhase(260,261,210,1f)==1f,"Last sub-frame of the channel is bounded");

// Two squares with exactly the same projected footprint. Only height
// should change the penumbra, even when an extra crown overlaps a rock.
void CheckPenumbra()
{
    var canvas=new Jade(new byte[512*512*4],512,35.5f);
    void Square(float x,float h)
    {
        Jade.Caster Point(float u,float v)=>new(x+u+.4016f*h,h-.055f,v-.5736f*h);
        canvas.Cast(new[]{Point(-1,-1),Point(1,-1),Point(1,1),Point(-1,1)},new[]{0,1,2,2,3,0},.235f);
    }
    Square(-4,.27f);
    Square(0,2.5f);
    Square(4,.27f);
    Square(4,2.5f);
    var mask=canvas.Penumbra();
    float At(float x)=>Jade.Occlusion(mask,x,0f);
    Check(Near(At(-4),.235f) && Near(At(0),.235f) && Near(At(4),.235f),"Caster overlap does not double shadow density");
    Check(At(1.13f)>At(-2.87f)+.01f && At(.87f)<At(-3.13f)-.01f,"Crown edge spreads farther than contact shadow");
    Check(Near(At(-2.87f),At(5.13f)) && Near(At(2),0),"Low occluder preserves the contact edge");
}
CheckPenumbra();
StoneWaterChecks.Run(Check);

// Exercise the production bake with a neutral swatch. Compare patches rather
// than individual noisy texels or compressed, platform-specific screenshots.
void CheckMapMaterials()
{
    const int size=400;
    var paint=new Jade(Enumerable.Repeat((byte)128,512*512*4).ToArray(),512,35.5f);
    paint.Segment(-18,26,18,26,7.6f,true);
    paint.Segment(-18,-26,18,-26,7.6f,true);
    paint.Segment(-10,0,10,0,4f,false);
    paint.Place(Jade.Kind.Spring,-14,14,4.5f);
    paint.Place(Jade.Kind.Grotto,14,-14,4.9f);
    var ink=paint.Bake(size);
    Check(ink.SequenceEqual(paint.Bake(size)),"Parallel terrain bake is repeatable");
    Vector4 Patch(int x,int z)
    {
        var sum=Vector4.Zero;
        int cx=size/2+x*5,cz=size/2+z*5;
        for(int j=cz-5;j<cz+5;j++)
        for(int i=cx-5;i<cx+5;i++)
        {
            int p=(i+size*j)*4;
            sum+=new Vector4(ink[p],ink[p+1],ink[p+2],ink[p+3]);
        }
        return sum/100;
    }
    var silver=Patch(0,26);
    var ochre=Patch(0,-26);
    var clay=Patch(0,0);
    var grass=Patch(0,5);
    Check(ochre.X-ochre.Z>silver.X-silver.Z+36,"Side lanes have contrasting stone temperatures");
    Check(clay.X-clay.Y>grass.X-grass.Y+12 && clay.X>grass.X+20,"Trail stands out against the meadow");
    var lotus=Patch(-14,14);
    var basalt=Patch(14,-14);
    Check(lotus.Y>lotus.Z-12 && basalt.Z>basalt.Y+24,"The two pools have distinct depths and colours");
    Check(lotus.W>250 && basalt.W>250 && silver.W+ochre.W+clay.W+grass.W==0,
        "Water animation is confined to the pools");
}
CheckMapMaterials();

// Repeat in both axes without a brightness step or an unpainted seam.
// Compare the wrap gradient with an interior gradient at the same scale.
void CheckJadeDetail()
{
    int n=Jade.DetailSize;
    var detail=Jade.BakeDetail();
    Check(n==512 && detail.Length==4*n*n && detail.SequenceEqual(Jade.BakeDetail()),
        "Terrain detail is deterministic RGBA data");
    for(int channel=0;channel<3;channel++)
    {
        int At(int x,int y)=>detail[(y*n+x)*4+channel];
        int seamX=0,seamY=0,innerX=0,innerY=0;
        for(int i=0;i<n;i++)
        {
            seamX+=Math.Abs(At(0,i)-At(n-1,i));
            seamY+=Math.Abs(At(i,0)-At(i,n-1));
            innerX+=Math.Abs(At(n/2,i)-At(n/2-1,i));
            innerY+=Math.Abs(At(i,n/2)-At(i,n/2-1));
        }
        Check(innerX>n && innerY>n && seamX<innerX*2 && seamY<innerY*2,
            "Visible, seamless detail channel "+channel);
    }
    byte[] Den(string reward)
    {
        var g=new Jade(new byte[512*512*4],512,35.5f);
        g.PlaceCamp(reward,4,-4);
        return g.Bake(256);
    }
    // Same location, same footprint size, different species.
    foreach(var pair in new[]{("purple","orange"),("small","special")})
    {
        var first=Den(pair.Item1);
        var second=Den(pair.Item2);
        int changed=0;
        for(int i=0;i<first.Length;i+=4)
            if(first[i]!=second[i] || first[i+1]!=second[i+1] || first[i+2]!=second[i+2])changed++;
        Check(changed>4 && changed<300,"Species engraving stays inside its den");
    }
}
CheckJadeDetail();

// Cross a carved lane with a path to the jungle. The shoulder should
// open at the junction, with the dry centre and spring mask left intact.
void CheckJadeJunction()
{
    const int size=480;
    byte[] Surface(bool branch,bool bisect)
    {
        var g=new Jade(Enumerable.Repeat((byte)128,512*512*4).ToArray(),512,35.5f);
        if(bisect)
        {
            g.Segment(-20,10,0,10,7.6f,true);
            g.Segment(0,10,20,10,7.6f,true);
        }
        else g.Segment(-20,10,20,10,7.6f,true);
        if(branch)g.Segment(6,10,6,24,4f,false);
        g.Place(Jade.Kind.Spring,6,24,4.5f);
        return g.Bake(size);
    }
    var road=Surface(false,false);
    var exit=Surface(true,false);
    var joined=Surface(true,true);
    int threshold=0,centre=0,far=0,water=0,joins=0,wet=0;
    for(int j=0;j<size;j++)
    for(int i=0;i<size;i++)
    {
        int p=4*(i+j*size);
        if(road[p+3]!=exit[p+3])water++;
        if(road[p+3]!=0)wet++;
        int Delta(byte[] other)=>Math.Abs(exit[p]-other[p])+Math.Abs(exit[p+1]-other[p+1])+
            Math.Abs(exit[p+2]-other[p+2]);
        if(Delta(joined)>3)joins++;
        if(Delta(road)<30)continue;
        float x=(i+.5f-size/2)/6,z=(j+.5f-size/2)/6;
        if(Math.Abs(x-6)>6)far++;
        if(Math.Abs(x-6)>1.5f)continue;
        if(Math.Abs(z-12.3f)<.6f)threshold++;
        if(Math.Abs(z-10)<.6f)centre++;
    }
    Check(water==0 && wet>500,"Trail cannot spill water animation onto the lane");
    Check(far==0 && threshold>32 && centre<8,"A visible break in each shoulder stops short of the lane centre");
    Check(joins<4,"Splitting a straight lane keeps the same paver rhythm");
}
CheckJadeJunction();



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
var kits = new[] { "ratibor", "granit", "iskra", "lada", "strizh", "mgla", "tikhon", "omela", "gorn", "veya", "klin", "asteria" };
foreach (string id in kits)
{
    for (int slot = 1; slot <= 3; slot++)
    {
        int cell = ArenaPresentation.SkillIcon(id,slot);
        Check(cell >= 0 && cell < 41 && tiles.Add(cell), $"Unique icon for {id} {slot}");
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
// A 90 Hz display can sustain 45 evenly paced frames with a 60 FPS ceiling.
// Keep the full surface under that cadence and still respond to real stalls.
var display18=new MobileFrameRatePolicy.DisplayPace();
Check(display18.Sample(120,60)==60 && display18.Sample(90,60)==45,"Recalculate budget after changing refresh");
Check(display18.Sample(double.NaN,60)==45 && display18.Sample(120,60)==45 &&
      display18.Sample(119.88,60)==60,"No oscillation from invalid or transient readings");
Check(display18.Sample(120,45)==40 && display18.Sample(90,45)==40 &&
      display18.Sample(90,45)==45,"Respect intermediate stress ceiling");
Check(display18.Sample(90,30)==30 && display18.Sample(120,120)==120,"Reset after changing lobby mode");
var stable18=new MobileRenderBudget.Governor();
int budget18=display18.Sample(120,60);
for(int f=0;f<450;f++)
{
    if(f%22==0)budget18=display18.Sample(f%88==22?120:90,60);
    stable18.Observe(1f/45f,true,budget18);
}
Check(stable18.Level==0&&!stable18.ReducedSurface,"Paced 45 must not trigger the 540p fallback");
for(int f=0;f<180;f++)stable18.Observe(1/22.5f,false,display18.Sample(90,60));
Check(stable18.ReducedSurface && stable18.Pending && stable18.Level==0,
    "22.5 FPS still requests lower detail without interrupting an active touch");
Check(stable18.Observe(1/22.5f,true,45) && stable18.Cap==600,"Defer actual resize until release");

var stack18=new ArenaPresentation.HeroBars();
for(int n=0;n<5;n++)
{
    stack18.Begin();
    float x=n==0?4:n==1?1528:771, y=n==2?10:n==3?690:332;
    for(int id=0;id<10;id++)stack18.Add(id,x,y);
    stack18.Pack(6,0,1536,0,720);
    Check(stack18.Get(6,out var player18)&&Near(player18.Y,y) &&
          Near(player18.X,Math.Clamp(x,72,1464)),"Focus marker anchored");
    for(int a=0;a<10;a++)
    {
        Check(stack18.Get(a,out var posA)&&posA.X>=72&&posA.X<=1464&&posA.Y>=9&&posA.Y<=701,
            "Visible players inside safe area");
        for(int b=0;b<a;b++)
            Check(stack18.Get(b,out var posB)&&(Math.Abs(posB.X-posA.X)>=143.9f||Math.Abs(posB.Y-posA.Y)>=28.9f),
                "Ten overlapping combatants remain distinguishable");
    }
}
stack18.Begin();
stack18.Add(3,672,312);stack18.Add(22,672,312);stack18.Pack(7,0,1500,0,720);
Check(!stack18.Get(7,out _)&&!stack18.Get(22,out _) && stack18.Get(3,out var lone18) &&
      lone18==new Vector2(672,312)&&stack18.CaptionFits(3),"Hidden actors never reserve a slot");
Check(stack18.CoverBadgeSlot(3,0,720)==BadgeSlot.Below && stack18.CoverBadgeSlot(3,0,340)==BadgeSlot.Above,
    "Concealment eye respects bottom inset");
stack18.Begin();stack18.Add(1,672,345);stack18.Add(0,672,310);stack18.Pack(0,0,1500,0,720);
Check(!stack18.CaptionFits(1)&&stack18.CaptionFits(0),"Suppress captions colliding with other bars");
Check(stack18.CoverBadgeSlot(0,0,720)==BadgeSlot.Above && stack18.CoverBadgeSlot(1,0,720)==BadgeSlot.Below,
    "Keep cover state away from a lower health bar");
foreach(int y in new[]{10,310})
{
    stack18.Begin();stack18.Add(0,672,y);stack18.Add(1,672,y+29);
    if(y>30)stack18.Add(2,672,y-29);
    stack18.Pack(0,0,1500,0,720);
    Check(stack18.CoverBadgeSlot(0,0,720)==BadgeSlot.Level,"Keep eye on screen and clear of stacked bars");
}
for(int j=0;j<128;j++)stack18.Pack(1,0,1500,0,720);
long pre18=GC.GetAllocatedBytesForCurrentThread();
for(int f=0;f<1000;f++)
{
    stack18.Begin();
    for(int i=0;i<10;i++)stack18.Add(i,640+i,400-i);
    stack18.Pack(f%10,0,1536,0,720);
}
Check(GC.GetAllocatedBytesForCurrentThread()==pre18,"No per-frame heap storage for hero labels");
// Pan, jumps across the diagonal, near-boundary clamping and different aspects.
// Compare the conservative mask against every bilinear neighbour in the view.
long queries18=0,frames18=0;
const float extent18=72;
for(int p=0;p<3;p++)
{
    var prev18=default(ArenaPresentation.SightWindow);
    int[,] age18=new int[48,48];
    float aspect=new[]{1.6f,2.05f,1536/677f}[p];
    for(int f=0;f<300;f++)
    {
        float ox=f<100?-31+f*.08f:f<200?31-(f-100)*.3f:0;
        float oz=f<100?-29+f*.04f:f<200?30-(f-100)*.4f:0;
        float tan=(float)Math.Tan(Math.PI*.1)*Math.Min(1,2.05f/aspect);
        float lo=999,hi=-999,side=0;
        foreach(float height in new[]{3f,-4.6f})
        foreach(float zsign in new[]{-1f,1f})
        {
            float dy=11.9f-zsign*tan*9.35f;
            float depth=(11.92f-height)/dy;
            float z=oz-8.35f+depth*(9.35f+zsign*tan*11.9f);
            lo=Math.Min(lo,z);hi=Math.Max(hi,z);
            side=Math.Max(side,depth*15.134f*tan*aspect);
        }
        var now18=new ArenaPresentation.SightWindow(48,extent18,ox-side,lo,ox+side,hi);
        for(int y=now18.Y0;y<now18.Y1;y++)for(int x=now18.X0;x<now18.X1;x++)
        {
            if(!prev18.Covers(x,y)||(y&3)==(f&3)){age18[x,y]=f+1;queries18++;}
            if(age18[x,y]==0||f+1-age18[x,y]>3)throw new InvalidOperationException("Stale visible fog");
        }
        foreach(float dz in new[]{-1.2f,1.2f})
        foreach(float dx in new[]{-1.2f,1.2f})
        foreach(float z in new[]{lo,hi})
        foreach(float x in new[]{ox-side,ox+side})
        {
            int u=(int)Math.Floor((.5f+(x+dx)/extent18)*48-.5f);
            int v=(int)Math.Floor((.5f+(z+dz)/extent18)*48-.5f);
            for(int i=0;i<2;i++)for(int j=0;j<2;j++)
                if(!now18.Covers(Math.Clamp(u+i,0,47),Math.Clamp(v+j,0,47)))throw new Exception("Uncovered bilinear neighbour");
        }
        frames18++;prev18=now18;
    }
}
Check(queries18<frames18*576/2,"Reduce terrain sight tests by at least half in the camera sweep");
Console.WriteLine($"CAMERA_MASK_OK sampled={queries18}, frames={frames18}, old={3*48*48+(frames18-3)*576}");

Check(DevicePerformanceReport.ValidTimer(5.4) && DevicePerformanceReport.ValidTimer(188.6)
    && !DevicePerformanceReport.ValidTimer(4294967.296) && !DevicePerformanceReport.ValidTimer(double.PositiveInfinity)
    && !DevicePerformanceReport.ValidTimer(double.NaN) && !DevicePerformanceReport.ValidTimer(0),
    "Reject profiling clock discontinuities independently of frame time");
var stalled18=new DevicePerformanceReport{version="v18"};
stalled18.Frame(12000,false);stalled18.RejectTimer();
Check(stalled18.ValidFor("v18") && stalled18.worstMs==12000 && stalled18.rejectedTimings==1,
    "A real long frame stays in the histogram even when a hardware timestamp is rejected");
Console.WriteLine($"HERO_PREVIEW_360_OK {count} assertions");
