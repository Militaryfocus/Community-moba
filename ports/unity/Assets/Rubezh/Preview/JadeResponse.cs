namespace Rubezh.Preview
{
    // One observer, one shore. Hidden and absent are different facts.
    // No target positions are retained across frames or replays.
    internal struct JadeResponse
    {
        internal enum Phase { Hidden, Waiting, Rest, Fight, Danger, Returning, Arrival, Departure, Reset }
        private int side;
        private uint sampled, pulseAt;
        private Phase prior, pulse;

        internal Phase Observe(int team, uint tick, Phase seen, uint tickRate, out float progress)
        {
            progress=0f;
            if(seen==Phase.Hidden)
            {
                this=default;
                return Phase.Hidden;
            }
            bool adjacent=prior!=Phase.Hidden && team==side && tick>=sampled && tick-sampled<=tickRate/3;
            if(!adjacent) pulse=Phase.Hidden;
            else if(seen!=prior)
            {
                pulseAt=tick;
                if(seen==Phase.Waiting) pulse=Phase.Departure;
                else if(seen==Phase.Rest && prior==Phase.Waiting) pulse=Phase.Arrival;
                else if(seen==Phase.Rest) pulse=Phase.Reset;
                else pulse=Phase.Hidden;
            }
            side=team;sampled=tick;prior=seen;
            if(pulse==Phase.Hidden)return seen;
            progress=(float)(tick-pulseAt)/System.Math.Max(1u,tickRate*3/4);
            if(progress<1f)return pulse;
            pulse=Phase.Hidden;
            progress=0f;
            return seen;
        }

        // A redacted shield is not a shield break. A new snapshot is not a
        // witnessed attack, even if it is the first view of a damaged tower.
        internal static bool Broken(bool continuous, bool standing, bool guarded, bool nowGuarded)
            => continuous && standing && guarded && !nowGuarded;
    }
}
