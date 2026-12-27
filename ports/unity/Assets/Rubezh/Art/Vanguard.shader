Shader "Rubezh/Vanguard"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull Off
        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf Lambert noforwardadd addshadow
        #include "UnityCG.cginc"
        struct Input
        {
            fixed4 color : COLOR;
            float3 worldNormal;
            float3 worldPos;
        };
        // One opaque pass. Vertex alpha selects cloth, bright metal, or a luminous inset.
        void surf(Input i, inout SurfaceOutput o)
        {
            half3 dye=i.color.rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
                dye=GammaToLinearSpace(dye);
            #endif
            half3 n=normalize(i.worldNormal);
            half3 eye=normalize(UnityWorldSpaceViewDir(i.worldPos));
            half edge=1.0h-saturate(abs(dot(eye,n)));
            half sky=saturate(n.y*.5h+.5h);
            half glow=saturate((i.color.a-.76h)*5.0h);
            half metal=saturate((i.color.a-.16h)*2.1h)*(1.0h-glow);
            half3 h=normalize(eye+half3(-.413h,.815h,-.405h));
            half glint=saturate(dot(h,n));
            glint*=glint; glint*=glint; glint*=glint;
            half3 reflected=lerp(half3(.24h,.31h,.43h),half3(.54h,.56h,.63h),sky);
            half3 rim=lerp(dye,half3(.53h,.83h,1.0h),.32h)*edge*edge*(.16h+.27h*metal)*sky;
            half3 highlight=lerp(dye,half3(1,.95h,.77h),.36h)*metal*glint*glint*.65h;
            half pulse=1.44h+.13h*sin(_Time.y*3.4h);
            o.Albedo=dye*(.54h-.28h*glow);
            o.Emission=dye*lerp(reflected,half3(pulse,pulse,pulse),glow)+highlight+rim;
            o.Alpha=1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
