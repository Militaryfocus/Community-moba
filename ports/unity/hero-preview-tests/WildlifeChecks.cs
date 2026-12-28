using Tracks=Rubezh.Preview.WildTracks;
using Jade=Rubezh.EditorTools.JadeCartography;

internal static class WildlifeChecks
{
    internal static void Run(Action<bool,string> check)
    {
        Tracks.Step s=default;
        s.Observe(30,0,1);
        for(uint i=31;i<35;i++)s.Observe(i,(i-30)*.14f,1);
        check(s.Wake && !s.Dash && s.Stamp==34,"One walking stride emits one bank crest");
        s.Observe(34,20,20);
        check(s.X<1 && s.Z==1,"Duplicate frame cannot advance a stride");
        s.Observe(35,1.4f,1);
        check(s.Wake && s.Dash && s.StartX==1.4f,"Dash replaces a small wake");
        s.Observe(36,8,2);
        check(!s.Wake && s.Speed==0,"A teleport does not trail through the map");
        s.Observe(37,9,2);
        s.Observe(43,9.5f,2);
        check(!s.Wake && !s.Dash,"Break tracking on sparse snapshots");
        s.Observe(44,10,2);
        s.Observe(1,10.5f,2);
        check(!s.Wake,"Seek discards old positions");
        s.Observe(2,11,2);
        for(uint t=3;t<16;t++)s.Observe(t,11,2);
        check(!s.Wake && s.Speed<.05f,"Stationary actors leave no permanent rings");
        Tracks.Perch p=default;
        check(p.Flight(15,true,11)<0 && p.Flight(23,true,4)==0 &&
            p.Flight(47,true,4)==.5f,"Perched, startled and airborne");
        check(p.Flight(48,false,4)<0 && p.Flight(49,true,11)<0,"Lose reaction when unseen");
        check(p.Flight(56,true,4)==0 && p.Flight(109,true,4)==1 &&
            p.Flight(111,true,4)==1,"No recurring flock around a stationary player");
        check(p.Flight(115,true,30)==1 && p.Flight(117,true,7)==0,"Leaving the grove re-arms takeoff");
        check(Enumerable.Range(0,4).Select(Tracks.TriangleBudget).SequenceEqual(new[]{0,128,320,512}),
            "Wildlife must fit each mobile profile");
        var field=new Jade(new byte[512*512*4],512,35.5f);
        const float h=2f;
        Jade.Caster V(float x,float z)=>new(x,h-.055f,z);
        var points=new[]{V(-.55f,-.5f),V(.55f,-.5f),V(.55f,.5f),V(-.55f,.5f)};
        field.Cast(points,new[]{0,1,2,2,3,0},.2f);
        check(Math.Abs(field.Reflection(0,-h*(9.35f/11.9f))-.2f)<.001f &&
            field.Reflection(0,0)==0 && field.Reflection(-.8f,1.14f)==0,
            "The reflected bank projects toward the camera, independent of sun shadows");
    }
}
