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

            // The broad key lights the weave. A second, much narrower lobe
            // picks out the bevels as the turntable moves. Keep both in the
            // existing pass without tangent streams, cubemaps or extra lights.
            half3 key=half3(-.413h,.815h,-.405h);
            half3 h=normalize(eye+key);
            half glint=saturate(dot(h,n));
            glint*=glint; glint*=glint; glint*=glint;
            half spot=glint*glint;
            spot*=spot;
            half3 sun=half3(1,.84h,.59h);
            half3 polar=half3(.33h,.72h,1);
            half3 spec=lerp(dye,sun,.46h)*metal*(.235h*glint+.57h*spot*spot);

            // A cool sky, a dark horizon and warm bounce from the paving.
            // Use the reflected direction to break the uniform silver line
            // on curved plates. The upper and lower bands have different widths.
            half3 ray=2.0h*facing*n-eye;
            half cloud=saturate(1.0h-abs(ray.y-.28h)*2.9h);
            half ledge=saturate(1.0h-abs(ray.y+.17h)*8.0h);
            half breakUp=saturate(.58h+ray.x*.39h-ray.z*.32h);
            half3 horizon=polar*(.38h+.36h*breakUp)*cloud*cloud+sun*.21h*ledge;
            half3 bounce=lerp(half3(.19h,.17h,.22h),half3(.45h,.49h,.58h),sky*sky);
            half3 armour=bounce*.65h+horizon;
            half3 fabric=bounce+sun*(.065h+.065h*saturate(dot(n,key)));
            half3 reflected=lerp(fabric,armour,metal);

            // Grazing light stays close to the local dye on fabric and hair.
            // Bare metal takes a colder, sharper edge. Preserve dark inlays.
            half3 rimColour=lerp(dye,polar,.14h+.26h*metal);
            half3 rim=rimColour*edge*edge*(.17h+.39h*metal)*sky;
            half pulse=1.19h+.07h*sin(_Time.y*3.4h);
            o.Albedo=dye*(.58h-.16h*metal-.36h*glow);
            o.Emission=dye*lerp(reflected,half3(pulse,pulse,pulse),glow)+spec+rim;
            o.Alpha=1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
