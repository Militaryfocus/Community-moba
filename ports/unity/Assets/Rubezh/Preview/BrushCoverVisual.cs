using UnityEngine;

namespace Rubezh.Preview
{
    // Presentation only; visibility and concealment remain authoritative in OfflineSkirmish.
    public sealed class BrushCoverVisual : MonoBehaviour
    {
        [SerializeField] private Vector2 center, radii;
        [SerializeField] private Renderer[] coverRenderers;
        private MaterialPropertyBlock block;
        private bool faded;
        private static readonly int Reveal=Shader.PropertyToID("_CoverReveal");

        public void Configure(Vector2 zoneCenter, Vector2 zoneRadii, Renderer[] renderers)
        {
            center=zoneCenter; radii=zoneRadii; coverRenderers=renderers;
        }

        public void SetSubject(Vector2 subject, bool visible)
        {
            // Only the already-visible local camera subject drives fading; no hostile data.
            float x=(subject.x-center.x)/Mathf.Max(.001f,radii.x);
            float y=(subject.y-center.y)/Mathf.Max(.001f,radii.y);
            bool next=visible&&x*x+y*y<=1f;
            if(next==faded)return;
            faded=next;
            if(block==null)block=new MaterialPropertyBlock();
            foreach(var renderer in coverRenderers)
            {
                if(renderer==null)continue;
                renderer.GetPropertyBlock(block);
                block.SetFloat(Reveal,next?.24f:1f);
                renderer.SetPropertyBlock(block);
            }
        }
    }
}
