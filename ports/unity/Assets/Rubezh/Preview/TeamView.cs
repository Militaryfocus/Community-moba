using Rubezh.Simulation;

namespace Rubezh.Preview
{
    // Team vision applies to retained UI events as well as actors. This class
    // has no camera input, commands or simulation writes.
    internal static class TeamView
    {
        internal static bool StructureDetails(OfflineSkirmish match, LaneCombat lanes, int index)
        {
            var b=lanes.Objectives.BuildingAt(index);
            return !match.UsesTeamVision || b.Team==match.LocalTeam ||
                match.CanSeePoint(match.LocalTeam,b.Position,lanes.KitBuildingRadius(index));
        }

        // A visible impact can outlive sight of its source. Drop the owner's
        // identity and origin permanently, including on ticks between frames.
        internal static bool Refresh(OfflineSkirmish match,int team,ref OfflineSkirmish.SkillVisualCue cue)
        {
            if(cue.Target>=0)
            {
                if(match.PlayerAt(cue.Target).Alive ? !match.CanSeeHero(team,cue.Target) :
                    !match.CanSeeCorpse(team,cue.Target))return false;
            }
            else if(!match.CanSeePoint(team,cue.Point))return false;

            if(cue.Owner>=0 && (!match.CanSeeHero(team,cue.Owner) ||
                (match.PlayerAt(cue.Owner).Hero.Spec.Team!=team && !match.CanSeePoint(team,cue.Origin))))
                cue=new OfflineSkirmish.SkillVisualCue(cue.Kind,-1,0,cue.Target,cue.Point,cue.Point,
                    cue.Radius,cue.Amount,false);
            return true;
        }
    }
}
