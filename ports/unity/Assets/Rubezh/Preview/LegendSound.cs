using System;

namespace Rubezh.Preview
{
    // Short, non-musical Foley accents. Independent deterministic noise
    // streams keep all randomness outside the combat and replay generators.
    internal static class LegendSound
    {
        internal const int Rate=22050,Stone=36,Grass=37,Water=38,Steel=39,Bow=40,
            Crystal=41,Shield=42,Coins=43,Turn=44,Count=45;
        private static readonly int[] body={840,91,177,433,165,560,270,115,143,652,384,76};
        private static readonly float[] grit={.8f,.42f,.6f,.87f,.95f,.28f,.61f,.48f,.33f,.57f,.73f,.29f};

        internal static float[] Make(int key)
        {
            if((uint)key>=Count)throw new ArgumentOutOfRangeException(nameof(key));
            bool spell=key<Stone;
            int hero=spell?key/3:0,form=spell?key%3:0;
            int ms=spell?130+form*64:key switch
            {Stone=>82,Grass=>107,Water=>158,Steel=>120,Bow=>108,Crystal=>176,Shield=>173,Coins=>154,_=>131};
            float hz=spell?body[hero]*(1+.17f*form):key switch
            {Stone=>114,Grass=>262,Water=>445,Steel=>750,Bow=>320,Crystal=>930,Shield=>146,Coins=>1280,_=>168};
            float noise=spell?grit[hero]:key switch
            {Grass=>.96f,Water=>.64f,Stone=>.53f,Steel=>.58f,Bow=>.78f,Turn=>.93f,_=>.27f};
            int n=ms*Rate/1000;
            var data=new float[n];
            uint seed=unchecked(2463534242u+(uint)key*71413u);
            float low=0,slow=0,prev=0;
            double phase=0;
            bool ringing=key==Coins || key==Steel || key==Crystal || hero==7 || hero==8;
            bool rising=key==Water || key==Turn || hero==11;
            for(int i=0;i<n;i++)
            {
                seed^=seed<<13;seed^=seed>>17;seed^=seed<<5;
                float white=(seed>>8)/8388608f-1;
                float u=i/(float)(n-1),fall=1-u;
                low+=(white-low)*(.1f+.7f*noise);
                slow+=(low-slow)*.071f;
                float breath=key==Grass || hero==0 ?low-prev:low-slow;
                prev=low;
                phase+=Math.PI*2/Rate*hz*(ringing?1+.07*fall:rising?.57+u*u*1.9:.62+fall*fall*1.4);
                double shell=Math.Sin(phase)*.6+Math.Sin(phase*(ringing?2.718:1.415))*.27;
                float attack=Math.Min(1,i/(float)(key==Grass||key==Turn?240:30));
                float echo=key==Coins || key==Water || form==2 ?Math.Max(0,1-Math.Abs(.4f-u)*12):0;
                float env=attack*fall*(fall+.51f*echo);
                data[i]=Math.Clamp((float)(env*(shell*(1-noise)+breath*noise*.85+slow*.32)),-.92f,.92f);
            }
            return data;
        }
    }
}
