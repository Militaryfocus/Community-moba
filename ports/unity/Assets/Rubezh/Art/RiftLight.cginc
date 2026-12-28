#ifndef RUBEZH_RIFT_LIGHT
#define RUBEZH_RIFT_LIGHT
// In battle the four channels contain softened occlusion on a light
// ray at 0.08, 0.88, 1.68 and 2.48 metres (see RiftOcclusion.cs).
sampler2D _RiftLightMap;
float4 _RiftKey;
half4 _RiftSunTint;
half4 _RiftSkyTint;
float2 RiftProjection(float3 world)
{
    float2 slope=_RiftKey.xz/max(.01,_RiftKey.y);
    return .5+(world.xz-(world.y+.055)*slope)/80.0;
}
half4 RiftLayers(float height)
{
    float layer=clamp((height-.08)*1.25,0,3);
    return saturate(1.0-abs(layer-float4(0,1,2,3)));
}
#endif
