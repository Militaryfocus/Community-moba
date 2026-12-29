#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using Rubezh.Simulation;

namespace Rubezh.Preview
{
    // Geometry and local slot decoding are independent of Unity's immediate-mode GUI.
    internal static class ShopLayout
    {
        internal static FightLayout.Box Panel(FightLayout layout)
        {
            var safe=layout.Safe;
            float s=layout.Scale;
            float width=Math.Min(safe.W-384*s,790*s);
            float x=Math.Min(safe.MidX-width*.5f,layout.Upgrade.X-12*s-width);
            return new FightLayout.Box(x,safe.MidY-301*s,width,602*s);
        }
        internal static FightLayout.Box Experience(FightLayout layout)
        {
            float s=layout.Scale;
            float start=Math.Max(layout.MapTool(0).Right+5*s,layout.Safe.MidX-242*s);
            float end=Math.Min(layout.Upgrade.X-5*s,layout.Safe.MidX+242*s);
            return new FightLayout.Box(start,layout.Safe.Y+172*s,end-start,158*s);
        }
        internal static FightLayout.Box Cell(FightLayout.Box panel,float s,int column,int columns,int y,int h)
        {
            float width=(panel.W-24*s)/columns;
            return new FightLayout.Box(panel.X+14*s+column*width,panel.Y+y*s,width-4*s,h*s);
        }

        // Preserve the v1 slot keys. Always decode into a new list so a partial
        // or incompatible save cannot replace a displayed plan or its queue.
        internal static string Key(string hero,int slot)
        {
            if(string.IsNullOrEmpty(hero)||(uint)slot>1)throw new ArgumentException("Invalid build slot");
            return "Arena.buyorder.v1."+hero+"."+slot.ToString(CultureInfo.InvariantCulture);
        }
        internal static string Encode(IReadOnlyList<int> items)=>string.Join(",",items);
        internal static MatchEconomy? Load(MatchEconomy shop,int seat,string raw,out List<int> items)
        {
            items=new List<int>(shop.SlotCount);
            if(string.IsNullOrEmpty(raw)||raw.Length>48)return null;
            var parsed=new List<int>(shop.SlotCount);
            foreach(string field in raw.Split(','))
            {
                if(!int.TryParse(field,NumberStyles.None,CultureInfo.InvariantCulture,out int id)||id<=0||
                   parsed.Count>=shop.SlotCount)return null;
                parsed.Add(id);
            }
            var wallet=shop.ProjectBuild(seat,parsed);
            if(wallet==null)return null;
            items=parsed;
            return wallet;
        }
    }
}
