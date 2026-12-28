using UnityEngine;

namespace Rubezh.Preview
{
    // Attached to the single presentation camera. No extra render target
    // or blit when disabled. IMGUI is composited afterwards at native UI size.
    [DisallowMultipleComponent]
    public sealed class ArenaEdgeFilter : MonoBehaviour
    {
        public Material filter;
        private void OnRenderImage(RenderTexture source,RenderTexture destination)
        {
            if(filter==null || !filter.shader.isSupported)Graphics.Blit(source,destination);
            else Graphics.Blit(source,destination,filter,0);
        }
    }
}
