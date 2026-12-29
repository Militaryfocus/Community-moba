#nullable enable
using System;
using System.Numerics;

namespace Rubezh.Preview
{
    // One source of GUI pixel bounds for rendering, pointer routing and device tests.
    // Only thumb controls switch sides. The map, scoreboard and shop stay put.
    internal readonly struct FightLayout
    {
        internal readonly struct Box
        {
            public readonly float X,Y,W,H;
            public float Right=>X+W;
            public float Bottom=>Y+H;
            public float MidX=>X+W*.5f;
            public float MidY=>Y+H*.5f;
            public Box(float x,float y,float width,float height)
            { X=x;Y=y;W=width;H=height; }
            public bool Contains(float x,float y)=>x>=X && x<Right && y>=Y && y<Bottom;
        }
        // Logical UI units relative to each original anchor. Never persist screen pixels.
        [Serializable] internal sealed class Deck
        {
            public float[] x=new float[9], y=new float[9], zoom={1,1,1,1,1,1,1,1,1};
            public float opacity=1,deadZone;
            public bool noSectors=false;
            public float RestFraction=>deadZone>0?deadZone:.10f;
            // An absent or zero override inherits the global alpha in v1 saves.
            public float[]? individual;
            public float Alpha(int id)=>individual!=null && (uint)id<individual.Length &&
                individual[id]>0 ? individual[id] : opacity;
            public void SetAlpha(int id,float alpha)
            {
                if((uint)id>=9)return;
                if(individual==null||individual.Length!=9)individual=new float[9];
                individual[id]=alpha;
            }

            public Deck Copy()=>new Deck
            {
                x=(float[])x.Clone(),y=(float[])y.Clone(),zoom=(float[])zoom.Clone(),opacity=opacity,deadZone=deadZone,noSectors=noSectors,
                individual=individual==null?null:(float[])individual.Clone()
            };

            public bool Sane()
            {
                if(deadZone!=0&&!(deadZone>=.05f&&deadZone<=.25f))return false;
                if(x?.Length!=9||y?.Length!=9||zoom?.Length!=9||!(opacity>=.4f && opacity<=1f))return false;
                if(individual!=null && individual.Length!=0 && individual.Length!=9)return false;
                if(individual!=null)
                    foreach(float alpha in individual)if(alpha!=0 && !(alpha>=.4f && alpha<=1f))return false;
                for(int i=0;i<9;i++)
                    if(!(Math.Abs(x[i])<=4096 && Math.Abs(y[i])<=4096 &&
                         zoom[i]>=.84f && zoom[i]<=(i==8?1.18f:1.45f)))return false;
                return true;
            }
        }
        private readonly Deck? deck;
        public float StickScale=>Scale*(deck?.zoom[7]??1f);
        private Box Placed(int id,Box original)
        {
            if(deck==null)return original;
            float w=original.W*deck.zoom[id],h=original.H*deck.zoom[id];
            return new Box(original.MidX+deck.x[id]*Scale-w*.5f,original.MidY+deck.y[id]*Scale-h*.5f,w,h);
        }
        public Box Control(int id)=>id switch
        {
            0=>Attack,1=>LastHit,2=>Building,3=>First,4=>Second,5=>Ultimate,6=>Cancel,
            7=>StickPlate,8=>Map,_=>throw new ArgumentOutOfRangeException(nameof(id))
        };
        // The default stick accepts touches anywhere in its movement pad.
        // Adjusted sticks are fixed, including in the in-editor test and on network QA.
        internal int HitControl(float x,float y)
        {
            if(Move.Contains(x,y))return 7;
            if(Map.Contains(x,y))return 8;
            for(int i=0;i<7;i++)
            {
                var b=Control(i);
                float dx=x-b.MidX,dy=y-b.MidY;
                if(dx*dx+dy*dy<=b.W*b.W*.25f)return i;
            }
            return -1;
        }

        private Box StickPlate
        {
            get
            {
                var p=StickAnchor(Vector2.Zero,false);
                float size=ArenaPresentation.StickPlate*StickScale;
                return new Box(p.X-size*.5f,p.Y-size*.5f,size,size);
            }
        }
        internal static bool Allowed(Deck? profile,float w,float h,bool mirror)
        {
            if(profile==null||!profile.Sane()||!(w>0 && h>0))return false;
            foreach(bool expanded in new[]{false,true})
            {
                var a=new FightLayout(0,0,w,h,mirror,expanded,profile);
                var s=a.Scale;
                // Validate full map and both spell layouts before accepting even one change.
                var fixedBoxes=new[]{a.Score,a.Fps,a.Objective,a.Shop,a.QuickAction,a.Upgrade,a.Pause,
                    a.Recall(false),a.Recall(true),a.Retribution,a.Recovery,a.Cloak,
                    new Box(w*.5f-200*s,h-164*s,400*s,46*s),new Box(w*.5f-135*s,h-115*s,270*s,28*s),
                    new Box(w-354*s,190*s,342*s,36*s),a.Route(0,3),a.Route(1,3),a.Route(2,3)};
                if(a.Objective.W<Math.Min(254*s,w*.24f))return false;
                var all=new[]{a.Attack,a.LastHit,a.Building,a.First,a.Second,a.Ultimate,a.Cancel,
                    a.Move,a.Map,a.MapTool(0),a.MapTool(1),a.MapTool(2),a.MapTool(3),a.MapTool(4),a.Guide};
                bool Hits(Box b,Box c)=>b.X<c.Right-.01f && b.Right>c.X+.01f && b.Y<c.Bottom-.01f && b.Bottom>c.Y+.01f;
                for(int i=0;i<all.Length-(expanded?0:1);i++)
                {
                    var b=all[i];
                    if(b.X<-.01f||b.Y<-.01f||b.Right>w+.01f||b.Bottom>h+.01f||b.W<56*s)return false;
                    for(int j=0;j<i;j++)if(Hits(b,all[j]))return false;
                    foreach(var c in fixedBoxes)if(Hits(b,c))return false;
                }
            }
            return true;
        }

        public readonly Box Safe;
        public readonly float Scale;
        private readonly bool left, expanded;
        public static float Density(float w,float h)=>Math.Min(w/1060f,h/720f);
        public FightLayout(float x,float y,float w,float h,bool left,bool expanded,Deck? profile=null)
        {
            deck=profile;
            Safe=new Box(x,y,w,h);
            Scale=Density(w,h);
            this.left=left;
            this.expanded=expanded;
        }
        private Box Bottom(float offset,float rise,float diameter)
        {
            float x=left?Safe.X+offset*Scale:Safe.Right-offset*Scale;
            return new Box(x-diameter*.5f*Scale,Safe.Bottom-(rise+diameter*.5f)*Scale,diameter*Scale,diameter*Scale);
        }
        public Box Attack=>Placed(0,Bottom(144,100,126));
        public Box LastHit=>Placed(1,Bottom(46,191,68));
        public Box Building=>Placed(2,Bottom(46,275,68));
        public Box First=>Placed(3,Bottom(282,94,88));
        public Box Second=>Placed(4,Bottom(240,213,90));
        public Box Ultimate=>Placed(5,Bottom(138,301,94));
        public Box Cancel=>Placed(6,Bottom(left&&expanded?442:155,420,80));
        public Box Recall(bool jungle)=>new Box(Safe.MidX+(jungle?(left?-9:-125):-67)*Scale,
            Safe.Bottom-83*Scale,134*Scale,72*Scale);
        public Box Retribution=>new Box(Safe.MidX+(left?-125:17)*Scale,Safe.Bottom-83*Scale,108*Scale,72*Scale);
        public Box Recovery=>new Box(Safe.MidX+(left?132:-200)*Scale,Safe.Bottom-83*Scale,68*Scale,72*Scale);
        public Box Cloak=>new Box(Safe.MidX+(left?-200:132)*Scale,Safe.Bottom-83*Scale,68*Scale,72*Scale);
        public Box Move
        {
            get
            {
                float width=Math.Min(480*Scale,Safe.W*.5f-206*Scale);
                var origin=new Box(left?Safe.Right-width:Safe.X,Safe.Bottom-350*Scale,width,350*Scale);
                if(deck==null || (deck.x[7]==0 && deck.y[7]==0 && deck.zoom[7]==1))return origin;
                float r=ArenaPresentation.StickPlate*.5f*StickScale;
                float inset=Math.Min(width*.5f,250f*Scale);
                return new Box((left?origin.Right-inset:origin.X+inset)+deck.x[7]*Scale-r,
                    origin.Bottom+(deck.y[7]-156f)*Scale-r,2*r,2*r);
            }
        }
        public Vector2 StickAnchor(Vector2 contact,bool active)
        {
            if(!(Scale>0f))return Vector2.Zero;
            var area=Move;
            if(area.W<=ArenaPresentation.StickPlate*StickScale+.01f)return new Vector2(area.MidX,area.MidY);
            var origin=new Vector2(area.X,area.Y);
            return origin+Scale*ArenaPresentation.StickCenter((contact-origin)/Scale,area.W/Scale,
                active,left,area.H/Scale);
        }

        // The expanded map reserves its bottom edge for a separate route action.
        // No part of the map loses its familiar tap / pan behaviour.
        public Box Map=>Placed(8,new Box(Safe.X+12*Scale,Safe.Y+12*Scale,(expanded?284:216)*Scale,(expanded?284:216)*Scale));
        public Box Guide=>new Box(Map.X,Map.Bottom+8*Scale,Map.W,58*Scale);
        // Expand, three tactical pings and snap back / cycle teammate.
        public Box MapTool(int index)=>new Box(Map.Right+10*Scale,Map.Y+index*72*Scale,62*Scale,62*Scale);
        public Box Pause=>new Box(Safe.Right-96*Scale,Safe.Y+236*Scale,80*Scale,76*Scale);
        // The training switch and quick purchase are mutually exclusive.
        public Box QuickAction=>new Box(Safe.Right-324*Scale,Safe.Y+5*Scale,150*Scale,64*Scale);
        public Box Shop=>new Box(Safe.Right-164*Scale,Safe.Y+4*Scale,148*Scale,66*Scale);
        public Box Upgrade=>new Box(Safe.Right-360*Scale,Safe.Y+76*Scale,348*Scale,112*Scale);
        public Box Score=>new Box(Safe.MidX-124*Scale,Safe.Y+9*Scale,248*Scale,44*Scale);
        public Box Fps=>new Box(Score.Right+5*Scale,Score.Y,72*Scale,Score.H);
        public Box Objective
        {
            get
            {
                float first=Math.Max(MapTool(0).Right+8*Scale,Safe.MidX-285*Scale);
                float last=Math.Min(Safe.Right-368*Scale,Safe.MidX+285*Scale);
                return new Box(first,Safe.Y+62*Scale,last-first,46*Scale);
            }
        }
        public Box Route(int index,int routes)
        {
            var banner=Objective;
            float step=Math.Min(154*Scale,banner.W/routes);
            return new Box(banner.MidX+(index-routes*.5f)*step+2*Scale,Safe.Y+114*Scale,step-4*Scale,54*Scale);
        }
        public bool CancelAt(float x,float y)
        {
            var button=Cancel;
            float dx=x-button.MidX,dy=y-button.MidY;
            // The very last safe pixel can mean full range on a downward dash.
            // End beyond it is an abort, never an accidental automatic cast.
            return !(x>=Safe.X && x<=Safe.Right && y>=Safe.Y && y<=Safe.Bottom) ||
                dx*dx+dy*dy<=button.W*button.W*.25f;
        }
    }
}
