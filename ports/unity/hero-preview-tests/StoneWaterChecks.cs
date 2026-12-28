using Jade=Rubezh.EditorTools.JadeCartography;

internal static class StoneWaterChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var terrain=new Jade(new byte[512*512*4],512,35.5f);
        terrain.Segment(-16,0,16,0,7.6f,true);
        terrain.Segment(-16,10,16,10,3f,false);
        terrain.Bake(80);
        float lane=terrain.MineralMask(0,0),trail=terrain.MineralMask(0,10),turf=terrain.MineralMask(0,16);
        check(lane==1 && trail>turf && trail<lane && turf==0,"Different finishes on paving, clay and turf");
        check(terrain.MineralMask(40,-40)==0 && terrain.MineralMask(-80,40)==0,"Skirt keeps matte finish");

        // Derive the projection independently from the Unity key rotation.
        float angle=35f*MathF.PI/180;
        float dx=-MathF.Sin(angle)*MathF.Tan(angle),dz=MathF.Sin(angle);
        void Slab(float x,float h)
        {
            Jade.Caster P(float a,float b)=>new(x+a-dx*h,h-.055f,b-dz*h);
            terrain.Cast(new[]{P(-1,-1),P(1,-1),P(1,1),P(-1,1)},new[]{0,1,2,2,3,0},.235f);
        }
        Slab(-4,.27f);
        Slab(0,1.55f);
        Slab(4,3.8f);
        var map=terrain.Penumbra();
        float Sample(float x)=>Jade.Occlusion(map,x,0);
        check(Math.Abs(Sample(4)-.235f)<.001f && Sample(-2.87f)<Sample(1.13f)-.01f &&
            Sample(1.13f)<Sample(5.13f)-.01f,"Equal solid centres with three different penumbra widths");
        var foot=new Jade.Caster(0,-.055f,0);
        var crown=new Jade.Caster(-3.8f*dx,3.8f-.055f,-3.8f*dz);
        check(Math.Abs(crown.X-foot.X)<.01f && Math.Abs(crown.Z-foot.Z)<.01f,
            "Tall caster follows the light projection to within a hundredth of a shadow texel");

        var packed=Jade.BakeDetail();
        const int n=Jade.DetailSize;
        int At(int x,int y,int c)=>packed[4*(((y+n)%n)*n+(x+n)%n)+c];
        // Slopes of one height field agree at mixed partials even across
        // the repeat seam. Allow for quantisation and occasional clipping.
        long curl=0,u=0,v=0,rough=0;
        for(int y=0;y<n;y++)
        for(int x=0;x<n;x++)
        {
            int du=At(x,y+2,0)-At(x,y-2,0);
            int dv=At(x+2,y,1)-At(x-2,y,1);
            curl+=Math.Abs(du-dv);
            u+=At(x,y,0)-127;
            v+=At(x,y,1)-127;
            rough+=Math.Abs(At(x,y,3)-At(x+5,y,3));
        }
        check(Math.Abs(u)<n*n && Math.Abs(v)<n*n && curl<2*n*n,"Normal map has no directional drift or seam");
        check(rough>12*n*n,"Packed micro-roughness varies independently of water coverage");
    }
}
