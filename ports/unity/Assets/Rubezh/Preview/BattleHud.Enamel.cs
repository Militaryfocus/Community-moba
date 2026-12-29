using UnityEngine;

namespace Rubezh.Preview
{
    internal static partial class BattleHud
    {
        internal static Texture2D Enamel;
        private static void Plate(Rect rect,int x,int y,int width,int height,Color tint)
        {
            if(Enamel==null || Event.current.type!=EventType.Repaint)return;
            var old=GUI.color;
            tint.a*=old.a;GUI.color=tint;
            // Each sample stays at least half a texel inside the tile.
            GUI.DrawTextureWithTexCoords(rect,Enamel,
                new Rect((x+.5f)/1024f,1f-(y+height-.5f)/512f,(width-1)/1024f,(height-1)/512f));
            GUI.color=old;
        }

        internal static void Bezel(Rect rect, Color tint, bool pressed=false, bool dim=false)
        {
            int tile=dim?2:tint.r>tint.b?1:0;
            Plate(rect,tile*192,0,192,192,pressed||dim?Color.white:Color.Lerp(Color.white,tint,.11f));
            if(pressed)
                Plate(Centered(rect.center,rect.width*1.14f),896,192,128,128,Color.white);
        }

        // Share the exact remaining-time sample with DrawSigil's radial mask.
        // Slice zero also means "unknown duration" in a network snapshot.
        // Its plate shades only the number and makes no progress claim.
        internal static void Recharge(Rect bounds,int slice)
        {
            if(Enamel==null || Event.current.type!=EventType.Repaint)return;
            int step=slice<=0?0:Mathf.Min(31,Mathf.Max(0,(64-slice)/2));
            int x=step<30?384+62*(step%10):768+62*(step-30);
            int y=step<30?324+62*(step/10):192;
            Plate(bounds,x,y,62,62,Color.white);
        }

        internal static void SkillCaption(Rect bounds,string text,int size,Color tint,int slot=0,bool mirror=false)
        {
            if(Event.current.type!=EventType.Repaint)return;
            // The second skill sits diagonally above the attack button.
            // Shift only its caption, clear of the upper-left attack rim.
            if(slot==2)bounds.x+=(mirror?1f:-1f)*bounds.height*1.57f;
            // Feather both ends. The original label still gets its full
            // translation width and the touch rect stays on the sigil.
            Plate(bounds,0,444,370,68,Color.white);
            Text(bounds,text,size,tint);
        }

        internal static void Crests(Rect score)
        {
            if(Enamel==null)Fill(score,Ink);
            else Plate(score,0,192,768,132,Color.white);
        }

        internal static void Purse(Rect button,string title,string money,bool open)
        {
            if(Event.current.type!=EventType.Repaint)return;
            var s=button.height/48;
            if(Enamel==null)Fill(button,Ink);
            else Plate(button,0,324,370,120,open?new Color(.72f,.89f,1f):Color.white);
            var line=new Rect(button.x+40*s,button.y+2*s,button.width-46*s,19*s);
            Text(line,title,Mathf.RoundToInt(13*s),Color.white);
            line.y+=17*s;line.height=24*s;
            Text(line,money,Mathf.RoundToInt((money.Length>11?13:16)*s),new Color(1f,.86f,.47f));
        }

        internal static void Health(Rect bar, float fraction, Color color, float scale, float progress=-1f,bool subject=false)
        {
            if(Event.current.type!=EventType.Repaint)return;
            var frame=new Rect(bar.x-2*scale,bar.y-2*scale,bar.width+4*scale,bar.height+(progress<0?4:8)*scale);
            Fill(new Rect(frame.x-scale,frame.y-scale,frame.width+2f*scale,frame.height+2*scale),
                subject?Amber:new Color(.22f,.33f,.40f,.92f));
            Fill(frame,new Color(.016f,.038f,.069f,.98f));
            Fill(new Rect(frame.x+frame.width*.14f,frame.yMax-scale,frame.width*.72f,scale),
                new Color(.72f,.63f,.41f,.84f));
            Fill(new Rect(frame.x,frame.y,frame.width,scale),new Color(.75f,.88f,.95f,.48f));
            var filled=new Rect(bar.x,bar.y,bar.width*Mathf.Clamp01(fraction),bar.height);
            Fill(filled,color);
            Fill(new Rect(bar.x,bar.y,filled.width,scale*2),Color.Lerp(color,Color.white,.45f));
            Fill(new Rect(bar.x,bar.yMax-scale*2,filled.width,scale*2),new Color(.01f,.09f,.17f,.34f));
            if(filled.width>2*scale && fraction<.99f)
                Fill(new Rect(filled.xMax-1.6f*scale,filled.y,1.6f*scale,filled.height),
                    Color.Lerp(color,Color.white,.68f));
            // An angular cap marks the last quarter even in monochrome.
            if(fraction>0 && fraction<=.25f)
            {
                var low=new Color(1f,.72f,.28f);
                Fill(new Rect(frame.x,frame.y,scale*2,bar.height+4*scale),low);
                Fill(new Rect(frame.x,frame.y,scale*6,scale*1.65f),low);
                Fill(new Rect(frame.x,bar.yMax,scale*6,scale*1.65f),low);
            }
            if(progress>=0)
                Fill(new Rect(bar.x,bar.yMax+scale,bar.width*Mathf.Clamp01(progress),3*scale),new Color(.32f,.78f,1));
        }
    }
}
