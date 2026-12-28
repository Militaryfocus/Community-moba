using Field=Rubezh.EditorTools.RiftOcclusion;
using Point=Rubezh.EditorTools.RiftOcclusion.Point;

internal static class RiftOcclusionChecks
{
    internal static void Run(Action<bool,string> check)
    {
        const int n=Field.Side,grid=Field.Grid;
        // Put a roof directly above a marked spot in *light* space.
        Point P(float x,float y,float z)=>new Point(x+(y-Field.Floor)*Field.SlopeX,
            y,z+(y-Field.Floor)*Field.SlopeZ);
        void Roof(Field f,float x,float h,bool flip=false)
        {
            var a=P(x-2,h,-2);var b=P(x+2,h,-2);
            var c=P(x+2,h,2);var d=P(x-2,h,2);
            if(flip){ f.Triangle(d,c,a); f.Triangle(c,b,a); }
            else { f.Triangle(a,b,c); f.Triangle(a,c,d); }
        }
        var a=new Field();
        var zero=a.Bake();
        check(zero.Length==n*n*4 && zero.All(x=>x==0),"Uncovered sky must remain clear");
        check(Field.Margins(zero).All(x=>x==0),"No geometry for empty field");
        Roof(a,0,.7f); Roof(a,10,3.8f); Roof(a,10,.7f); Roof(a,10,3.8f);
        Roof(a,-10,.24f); Roof(a,25,-.1f); Roof(a,42,1.8f);
        a.Triangle(P(0,5,0),P(0,5,0),P(0,5,3));
        var b=new Field();
        Roof(b,-10,.24f,true); Roof(b,10,3.8f,true); Roof(b,0,.7f,true);
        var mask=a.Bake();
        check(mask.SequenceEqual(b.Bake()),"Caster overlap, winding, order, degeneracy and clipping");
        int Pixel(float x)=>4*((n/2)*n+(int)((x/Field.Span+.5f)*n));
        int low=Pixel(0),high=Pixel(10),partial=Pixel(-10);
        check(mask[low]==255 && mask[low+1]==0 && mask[low+3]==0,"Low wall leaves heads in light");
        check(mask[high]==255 && mask[high+3]==255,"Upper canopy reaches every lower layer");
        check(mask[partial] is >=126 and <=129 && mask[partial+1]==0,"Smooth near contact");
        check(mask[Pixel(8)] is >0 and <255 && mask[Pixel(7)]==0,"Penumbra confined to the silhouette");
        bool monotone=true;
        for(int i=0;i<mask.Length;i+=4)
            monotone &= mask[i]>=mask[i+1] && mask[i+1]>=mask[i+2] && mask[i+2]>=mask[i+3];
        check(monotone,"A higher receiver may never be darker on the same ray");
        var weights=Field.Margins(mask);
        int middle=(grid+1)*(grid/2)+grid/2;
        check(weights[middle]==0 && weights[middle+grid/8]>.98f,"Only raised cover admits shafts");
        check(weights.Length==(grid+1)*(grid+1) && weights.All(w=>w is >=0 and <=1),"Bounded edge weights");
        float angle=35*MathF.PI/180;
        check(MathF.Abs(MathF.Sin(angle)*MathF.Tan(angle)-Field.SlopeX)<.0001f &&
            MathF.Abs(-MathF.Cos(angle)*MathF.Tan(angle)-Field.SlopeZ)<.0001f,"Battle sun and field alignment");
    }
}
