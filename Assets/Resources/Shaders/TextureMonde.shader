// Texture plaquée « vue du dessus » en coordonnées MONDE (X, Z) : pas besoin d'UV dans le modèle.
// Utilisé par CityLife pour donner de la matière aux toits (ardoise, tuiles, zinc) et aux routes (asphalte).
// _UseVertexColor = 1 : la couleur de chaque bâtiment vient des couleurs de sommets (calculées par CityLife).
Shader "GodzillaRoyale/TextureMonde"
{
    Properties
    {
        _Color ("Couleur", Color) = (1,1,1,1)
        _MainTex ("Texture", 2D) = "white" {}
        _Scale ("Répétitions par unité", Float) = 8
        _Detail ("Force de la texture", Range(0,1)) = 1
        _UseVertexColor ("Couleur par sommet", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="Always" }
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            fixed4 _Color;
            float _Scale, _Detail, _UseVertexColor;

            struct appdata { float4 vertex : POSITION; float3 normal : NORMAL; fixed4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float3 wpos : TEXCOORD0; float3 n : TEXCOORD1; fixed4 color : COLOR; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.wpos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.n = UnityObjectToWorldNormal(v.normal);
                o.color = v.color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                fixed3 tex = tex2D(_MainTex, i.wpos.xz * _Scale).rgb;
                fixed3 baseCol = lerp(fixed3(1,1,1), tex, _Detail) * _Color.rgb;
                baseCol *= lerp(fixed3(1,1,1), i.color.rgb, _UseVertexColor);
                // Sans éclairage (image projetée bien lisible) : les faces verticales un peu plus sombres
                float shade = 0.75 + 0.25 * saturate(normalize(i.n).y);
                return fixed4(baseCol * shade, 1);
            }
            ENDCG
        }
    }
    Fallback "Diffuse"
}
