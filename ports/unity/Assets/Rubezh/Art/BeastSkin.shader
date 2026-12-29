Shader "Rubezh/BeastSkin"
{
    Properties
    {
        [HideInInspector] _BeastVital("Hit, windup, wounds, pulse",Vector)=(0,0,0,0)
        [HideInInspector] _BeastMarch("Lord evolution",Vector)=(0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull Off
        CGPROGRAM
        #pragma target 3.0
        #pragma surface surf Lambert vertex:carve noforwardadd addshadow exclude_path:deferred
        #pragma multi_compile __ RUBEZH_TERRAIN_LOW
        #include "UnityCG.cginc"
        #include "RiftLight.cginc"
        half4 _BeastVital, _BeastMarch;
        half4 _RiftHour;
        struct Input {
            fixed4 color : COLOR;
            float2 scaleUV;
            half2 plate;
            float3 worldNormal;
            float3 worldPos;
        };
        void carve(inout appdata_full v,out Input data)
        {
            UNITY_INITIALIZE_OUTPUT(Input,data);
            data.scaleUV=v.texcoord.xy;
            data.plate=v.texcoord1.xy;
        }
        void surf(Input i,inout SurfaceOutput o)
        {
            half3 dye=i.color.rgb;
            #ifndef UNITY_COLORSPACE_GAMMA
                dye=GammaToLinearSpace(dye);
            #endif
            half3 n=normalize(i.worldNormal);
            half sky=saturate(n.y*.5h+.5h);
            half3 view=normalize(UnityWorldSpaceViewDir(i.worldPos));
            half edge=1.0h-saturate(abs(dot(n,view)));
            half mask=saturate((i.color.a-.76h)*6.0h);
            half enamel=saturate((i.color.a-.13h)*2.5h);
            half relief=0,shade=0;
            #if !defined(RUBEZH_TERRAIN_LOW)
                // Interlocking arcs stay attached to the rest mesh as the
                // skin deforms. Fade to plain paint below pixel resolution.
                float2 cell=i.scaleUV;
                float fade=saturate(1.0-length(fwidth(cell))*2.6);
                cell.x+=.5*floor(cell.y);
                cell=frac(cell)-.5;
                float arc=cell.y+cell.x*cell.x*1.5-.16;
                relief=saturate(1-abs(arc)*8.0)*fade*sky*(1-mask);
                shade=dot(tex2D(_RiftLightMap,RiftProjection(i.worldPos)),RiftLayers(i.worldPos.y));
            #endif
            half3 hot=half3(1,.51,.19);
            half3 sun=_RiftSunTint.rgb;
            half3 skyFill=_RiftSkyTint.rgb;
            half3 rim=lerp(skyFill,hot,_BeastVital.y*.8h);
            half3 fill=lerp(sun*.19h,skyFill*.78h,sky)*(1-.39h*shade);
            half pulse=1.1h+.12h*_BeastVital.w+.19h*_BeastVital.z;
            half glint=saturate(dot(reflect(-view,n),_RiftKey.xyz));
            glint*=glint; glint*=glint; glint*=glint;
            o.Albedo=dye*(.55h-.29h*mask-.15h*relief)*(1-.26h*shade);
            o.Emission=dye*lerp(fill,half3(pulse,pulse,pulse),mask)
                +rim*edge*edge*(.15h+.49h*_BeastVital.y)
                +sun*(relief*.093h+glint*glint*.21h*enamel)*(1-shade)
                +half3(.57,.34,.19)*_BeastVital.x+mask*hot*.22h*_BeastVital.y;
            // A glint runs from the centre of the shell to its edge
            // after a real hit. The keel is brightest at twilight.
            half ring=saturate(1-abs(i.plate.y-_BeastVital.x)*4.5h);
            half flash=ring*saturate(_BeastVital.x*6.0h);
            half3 nacre=lerp(half3(.09,.69,.79),half3(.93,.88,.53),flash);
            o.Emission+=nacre*(i.plate.x*(flash*.61h+relief*.19h)
                +i.plate.y*(.18h+_RiftHour.w*.35h+.19h*_BeastVital.w));
            o.Emission+=half3(.84,.51,.18)*_BeastMarch.x*(.47h*mask+.39h*edge*edge*sky);
            o.Alpha=1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
