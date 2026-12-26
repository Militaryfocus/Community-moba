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
        struct Input { fixed4 color : COLOR; float3 localPosition; half2 facets; };
        void vert(inout appdata_full v,out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input,o);
            o.localPosition=v.vertex.xyz;
            // Facet highlights are baked into the vertex response. The slow
            // crystal pulse is shared across factions and costs no draw calls.
            o.facets.x=saturate(dot(v.normal,float3(-.49,.73,.47))*.5+.5);
            o.facets.y=.5+.5*sin(_Time.y*1.75+v.vertex.y*2.8);
        }
        void surf(Input i,inout SurfaceOutputStandard o)
        {
            half c=i.color.a;
            half gold=step(.3h,c)*(1-step(.5h,c));
            half enamel=step(.5h,c)*(1-step(.7h,c));
            half crystal=step(.7h,c)*(1-step(.9h,c));
            half inlay=step(.9h,c);
            half grain=frac(dot(i.localPosition,float3(13.13,29.97,7.17)))*2-1;
            half stone=1-step(.3h,c);
            half face=i.facets.x;
            half3 tint=i.color.rgb;
            half3 gilt=lerp(half3(.36h,.16h,.06h),half3(1h,.78h,.39h),face*face);
            tint=lerp(tint,gilt,gold);
            tint*=lerp(half3(.64h,.78h,.97h),half3(1.12h,1.10h,1.04h),face);
            o.Albedo=tint*(1+.042h*grain*stone);
            o.Metallic=gold*.65h+enamel*.12h+crystal*.14h+inlay*.12h;
            o.Smoothness=stone*.21h+gold*.45h+enamel*.32h+crystal*.69h+inlay*.55h;
            half glint=face*face*face*face;
            o.Emission=tint*(crystal*(.27h+.26h*i.facets.y)+inlay*.64h+gold*.14h);
            o.Emission+=half3(.62h,.78h,1h)*glint*(crystal*.64h+inlay*.21h);
            o.Alpha=1;
        }
        ENDCG
    }
}
