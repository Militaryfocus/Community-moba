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
            half facing=dot(eye,n);
            half edge=1.0h-saturate(abs(facing));
            half sky=saturate(n.y*.5h+.5h);
            half glow=saturate((i.color.a-.76h)*5.0h);
            half metal=saturate((i.color.a-.16h)*2.1h)*(1.0h-glow);
            half3 h=normalize(eye+half3(-.413h,.815h,-.405h));
            half glint=saturate(dot(h,n));
            glint*=glint; glint*=glint; glint*=glint;
            // Cloth and skin keep a broad, warm key and a subdued blue bounce.
            // The horizon travels over polished armour when the hero turns.
            // Only the vertical component of reflect(-eye,n) is needed here.
            half horizon=2.0h*facing*n.y-eye.y;
            half stripe=saturate(1.0h-abs(horizon-.14h)*3.1h);
            half3 reflected=lerp(half3(.23h,.28h,.39h),half3(.60h,.57h,.55h),sky);
            reflected+=metal*(half3(.07h,.13h,.22h)*stripe*stripe-.045h);
            half3 rim=lerp(dye,half3(.49h,.81h,1.0h),.29h)*edge*edge*(.13h+.31h*metal)*sky;
            // Keep a soft lobe at combat scale and a smaller pin light on
            // shield edges and filigree. Both reuse the same half vector.
            half spot=glint*glint;
            half3 highlight=lerp(dye,half3(1,.95h,.79h),.39h)*metal*(.26h*glint+.48h*spot*spot);
            half pulse=1.30h+.10h*sin(_Time.y*3.4h);
            o.Albedo=dye*(.56h-.08h*metal-.32h*glow);
            o.Emission=dye*lerp(reflected,half3(pulse,pulse,pulse),glow)+highlight+rim;
            o.Alpha=1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
