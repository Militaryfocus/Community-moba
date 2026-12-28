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
        public readonly Box Safe;
        public readonly float Scale;
        private readonly bool left, expanded;
        public static float Density(float w,float h)=>Math.Min(w/1060f,h/720f);
        public FightLayout(float x,float y,float w,float h,bool left,bool expanded)
        {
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
        public Box Attack=>Bottom(144,100,126);
        public Box LastHit=>Bottom(46,191,68);
        public Box Building=>Bottom(46,275,68);
        public Box First=>Bottom(282,94,88);
        public Box Second=>Bottom(240,213,90);
        public Box Ultimate=>Bottom(138,301,94);
        public Box Cancel=>Bottom(left&&expanded?442:155,420,80);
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
                return new Box(left?Safe.Right-width:Safe.X,Safe.Bottom-350*Scale,width,350*Scale);
            }
        }
        public Vector2 StickAnchor(Vector2 contact,bool active)
        {
            if(!(Scale>0f))return Vector2.Zero;
            var area=Move;
            var origin=new Vector2(area.X,area.Y);
            return origin+Scale*ArenaPresentation.StickCenter((contact-origin)/Scale,area.W/Scale,
                active,left,area.H/Scale);
        }

        // The expanded map reserves its bottom edge for a separate route action.
        // No part of the map loses its familiar tap / pan behaviour.
        public Box Map=>new Box(Safe.X+12*Scale,Safe.Y+12*Scale,(expanded?284:216)*Scale,(expanded?284:216)*Scale);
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
