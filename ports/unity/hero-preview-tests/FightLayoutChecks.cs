using System.Numerics;
using Rubezh.Preview;
using Box = Rubezh.Preview.FightLayout.Box;

internal static class FightLayoutChecks
{
    internal static void Run(Action<bool,string> check)
    {
        // Safe rectangles, not full displays. Include offset cutouts, tablets,
        // narrow split windows and phones with unequal left and right insets.
        var screens=new[]{(0,0,800,600),(40,12,712,680),(0,0,1060,720),(54,22,1164,653),
            (0,0,1280,720),(16,8,1528,688),(96,0,2204,1044),(48,8,2380,1580)};
        int count=0;
        foreach(var (x,y,w,h) in screens)
        foreach(bool left in new[]{false,true})
        foreach(bool expanded in new[]{false,true})
        foreach(bool jungle in new[]{false,true})
        {
            var a=new FightLayout(x,y,w,h,left,expanded);
            var deck=new FightLayout.Deck();
            deck.opacity=.75f;
            check(deck.Alpha(8)==.75f,"legacy opacity fallback");
            deck.SetAlpha(8,.42f);
            var prior=deck.Copy();
            deck.SetAlpha(8,.91f);
            check(prior.Alpha(8)==.42f && deck.Alpha(8)==.91f && deck.Alpha(1)==.75f,"independent map alpha and undo snapshot");
            deck.SetAlpha(5,float.NaN);
            check(!FightLayout.Allowed(deck,w,h,left),"NaN alpha must not reach HUD");
            deck=new FightLayout.Deck{individual=Array.Empty<float>()};
            deck.SetAlpha(7,.5f);
            check(deck.Sane()&&deck.Alpha(7)==.5f,"empty legacy alpha table");
            deck=new FightLayout.Deck();
            check(FightLayout.Allowed(deck,w,h,left),"Stock deck: "+w+" / "+left);
            deck.zoom[0]=.9f;deck.opacity=.51f;deck.x[0]=left?1:-1;deck.y[0]=2;
            check(FightLayout.Allowed(deck,w,h,left),"Adjusted attack rejected");
            var tuned=new FightLayout(x,y,w,h,left,expanded,deck);
            check(Math.Abs(tuned.Attack.W-a.Attack.W*.9f)<.01f &&
                tuned.Attack.Contains(tuned.Attack.MidX,tuned.Attack.MidY),"Scaled input and rendering");
            deck.x[0]=(a.First.MidX-a.Attack.MidX)/a.Scale;
            deck.y[0]=(a.First.MidY-a.Attack.MidY)/a.Scale;
            check(!FightLayout.Allowed(deck,w,h,left),"Overlapping controls accepted");
            deck=new FightLayout.Deck();deck.y[8]=-100f;
            check(!FightLayout.Allowed(deck,w,h,left),"Cutout violation");
            deck.y[8]=0;deck.zoom[7]=.91f;deck.y[7]=-7;
            check(FightLayout.Allowed(deck,w,h,left),"Valid stick placement unavailable");
            var anchorLayout=new FightLayout(x,y,w,h,left,expanded,deck);
            var custom=anchorLayout.StickAnchor(Vector2.Zero,false);
            check(anchorLayout.Move.Contains(custom.X,custom.Y),"Stick placement divergence");
            var saved=deck.Copy();
            deck.zoom[7]=1.25f;deck.x[1]=100;deck.y[0]=14;
            check(saved.zoom[7]==.91f && saved.x[1]==0 && saved.y[0]==0,"Independent rollback snapshot");
            var editor=new FightLayout(x,y,w,h,left,expanded,saved);
            for(int id=0;id<9;id++)
            {
                var button=editor.Control(id);
                check(editor.HitControl(button.MidX,button.MidY)==id,"Wrong test target "+id);
                if(id<7)check(editor.HitControl(button.X+1,button.Y+1)!=id,"Circular hit bounds "+id);
            }
            check(editor.HitControl(editor.Move.X+1,editor.Move.Y+1)==7 &&
                editor.HitControl(x-10,y-4)==-1 && editor.CancelAt(x-10,y-4),"Test matches movement and cancel routing");
            deck.opacity=float.NaN;
            check(!FightLayout.Allowed(deck,w,h,left),"Non-finite HUD settings");
            deck=new FightLayout.Deck{zoom=Array.Empty<float>()};
            check(!FightLayout.Allowed(deck,w,h,left),"Truncated HUD settings");
            var mirror=new FightLayout(x,y,w,h,!left,expanded);
            float s=a.Scale;
            var zones=new Dictionary<string,Box>
            {
                ["move"]=a.Move,["attack"]=a.Attack,["last hit"]=a.LastHit,["building"]=a.Building,
                ["first"]=a.First,["second"]=a.Second,["ultimate"]=a.Ultimate,["cancel"]=a.Cancel,
                ["recall"]=a.Recall(jungle),["map"]=a.Map,["score"]=a.Score,["fps"]=a.Fps,["pause"]=a.Pause,
                ["guardian"]=a.Objective,["shop"]=a.Shop,["upgrades"]=a.Upgrade,
                ["practice or quick purchase"]=a.QuickAction,
                ["exercise metrics"]=new Box(x+w*.5f-200*s,y+h-164*s,400*s,46*s),
                ["vitals"]=new Box(x+w*.5f-135*s,y+h-115*s,270*s,28*s),
                ["trait"]=new Box(x+w-354*s,y+190*s,342*s,36*s)
            };
            if(expanded)zones["show route"]=a.Guide;
            for(int i=0;i<5;i++)zones["map tool "+i]=a.MapTool(i);
            for(int i=0;i<3;i++)zones["blessing "+i]=a.Route(i,3);
            if(jungle){zones["retribution"]=a.Retribution;zones["recovery"]=a.Recovery;zones["cloak"]=a.Cloak;}
            var device=$"{w}×{h} left={left} map={expanded} jungle={jungle}";
            check(a.MapTool(1).W>=60*s && a.MapTool(1).H>=60*s &&
                  a.MapTool(2).Y-a.MapTool(1).Bottom>=9*s &&
                  a.MapTool(1).X-a.Map.Right>=9*s && a.Shop.H>=64*s && a.Pause.H>=72*s,
                  "Small or crowded secondary controls: "+device);
            foreach(var (name,box) in zones)
            {
                check(box.X>=x-.01f && box.Y>=y-.01f && box.Right<=x+w+.01f && box.Bottom<=y+h+.01f &&
                      box.W>0 && box.H>0 && box.Contains(box.MidX,box.MidY),name+" outside "+device);
                foreach(var (other,b) in zones)
                    if(string.CompareOrdinal(name,other)<0)
                        check(box.X>=b.Right-.01f||box.Right<=b.X+.01f||box.Y>=b.Bottom-.01f||box.Bottom<=b.Y+.01f,
                            name+" touches "+other+" on "+device);
            }
            foreach(var (p,q) in new[]{(a.Move,mirror.Move),(a.First,mirror.First),(a.Second,mirror.Second),
                (a.Ultimate,mirror.Ultimate),(a.Attack,mirror.Attack),(a.Building,mirror.Building),
                (a.LastHit,mirror.LastHit),(a.Recovery,mirror.Recovery),(a.Cloak,mirror.Cloak),(a.Retribution,mirror.Retribution),(a.Recall(jungle),mirror.Recall(jungle))})
                check(Math.Abs(p.MidX+q.MidX-2*a.Safe.MidX)<.01f&&p.Y==q.Y,"Bad mirror on "+device);
            foreach(bool active in new[]{false,true})
            foreach(var contact in new[]{Vector2.Zero,new Vector2(x+w+10,y+h+10),new Vector2(a.Move.MidX,a.Move.MidY)})
            {
                var anchor=a.StickAnchor(contact,active);
                float r=ArenaPresentation.StickPlate*.5f*s;
                check(anchor.X-r>=a.Move.X-.01f && anchor.X+r<=a.Move.Right+.01f &&
                    anchor.Y-r>=a.Move.Y-.01f && anchor.Y+r<=a.Move.Bottom+.01f,"Stick crosses HUD on "+device);
            }
            check(a.CancelAt(a.Cancel.MidX,a.Cancel.MidY)&&!a.CancelAt(a.First.MidX,a.First.MidY) &&
                a.CancelAt(x-1,y)&&a.CancelAt(x+w+1,y)&&a.CancelAt(x,y-1)&&a.CancelAt(x,y+h+1),
                "A release outside the usable field must cancel: "+device);
            // One thumb moves. The other aims down to the last safe pixel, or
            // cancels on the dial. Releasing it must not clear the first thumb.
            var movement=ArenaPresentation.StickInput(Vector2.UnitX*48*s,s);
            float travel=a.Safe.Bottom-a.First.MidY;
            var cast=ArenaPresentation.SkillDrag(new Vector2(0,-travel),s,Vector2.UnitX,Vector2.UnitY,
                new Vector2(a.First.MidX-x,travel),new Vector2(w,h));
            check(!a.CancelAt(a.First.MidX,a.Safe.Bottom) && Vector2.Distance(cast,-Vector2.UnitY)<.0001f &&
                Vector2.Distance(movement,Vector2.UnitX)<.0001f,"Full dash while moving: "+device);
            foreach(bool cancel in new[]{true,false})
            {
                var buffer=new ArenaPresentation.SkillBuffer();
                check(buffer.Begin(1,cast,30,1,0),"Ready skill: "+device);
                var release=cancel?a.Cancel:a.First;
                int fired=buffer.Poll(30,1,0,false,a.CancelAt(release.MidX,release.MidY),out var direction);
                check(fired==(cancel?0:1) && (cancel || direction==cast) &&
                    buffer.Poll(31,1.03,0,false,false,out _)==0,"Cast once or cancel: "+device);
            }
            count++;
        }
        foreach(var (remaining,slice) in new[]{(120,63),(60,32),(1,1),(0,0)})
            check(ArenaPresentation.RemainingSlice(remaining,120)==slice,"Blink progress "+remaining);
        check(ArenaPresentation.RemainingSlice(8,0)==0,"Unknown cooldown has no radial progress");
        Console.WriteLine($"Fight HUD: {count} safe-area, hand, map and jungle combinations");
    }
}
