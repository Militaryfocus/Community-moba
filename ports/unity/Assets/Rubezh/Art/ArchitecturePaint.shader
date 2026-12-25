Shader "Rubezh/ArchitecturePaint"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull Back
        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows addshadow vertex:vert
        #pragma target 3.0
        #pragma instancing_options forcemaxcount:16
        struct Input { fixed4 color : COLOR; float3 localPosition; };
        void vert(inout appdata_full v,out Input o)
        { UNITY_INITIALIZE_OUTPUT(Input,o);o.localPosition=v.vertex.xyz; }
        void surf(Input i,inout SurfaceOutputStandard o)
        {
            half c=i.color.a;
            half gold=step(.3h,c)*(1-step(.5h,c));
            half enamel=step(.5h,c)*(1-step(.7h,c));
            half crystal=step(.7h,c)*(1-step(.9h,c));
            half inlay=step(.9h,c);
            half grain=frac(dot(i.localPosition,float3(13.13,29.97,7.17)))*2-1;
            half stone=1-step(.3h,c);
            o.Albedo=i.color.rgb*(1+.055h*grain*stone);
            o.Metallic=gold*.65h+enamel*.12h+crystal*.14h+inlay*.12h;
            o.Smoothness=stone*.21h+gold*.45h+enamel*.32h+crystal*.69h+inlay*.55h;
            o.Emission=i.color.rgb*(crystal*.42h+inlay*.65h);
            o.Alpha=1;
        }
        ENDCG
    }
}
