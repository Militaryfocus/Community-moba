using UnityEngine;

namespace Rubezh.Preview
{
    // Presentation only; visibility and concealment remain authoritative in OfflineSkirmish.
    public sealed class BrushCoverVisual : MonoBehaviour
    {
        [SerializeField] private Vector2 center, radii;
        [SerializeField] private Renderer[] coverRenderers;
        private MaterialPropertyBlock block;
        private Vector4 applied;
        private static readonly int Subject=Shader.PropertyToID("_CoverSubject");

        public void Configure(Vector2 zoneCenter, Vector2 zoneRadii, Renderer[] renderers)
        {
            center=zoneCenter; radii=zoneRadii; coverRenderers=renderers;
        }

        public void SetSubject(Vector2 subject, bool visible, bool concealed)
        {
            // Never retain an unseen subject's position on the renderer.
            float pressure=ArenaPresentation.BrushPressure(subject.x-center.x,subject.y-center.y,
                radii.x,radii.y,visible);
            var next=pressure>0f ? new Vector4(subject.x,subject.y,concealed?1f:0f,pressure) : Vector4.zero;
            if(next.Equals(applied))return;
            applied=next;
            if(block==null)block=new MaterialPropertyBlock();
            foreach(var renderer in coverRenderers)
            {
                if(renderer==null)continue;
                renderer.GetPropertyBlock(block);
                block.SetVector(Subject,next);
                renderer.SetPropertyBlock(block);
            }
        }
    }
}
