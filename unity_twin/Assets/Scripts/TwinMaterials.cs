using UnityEngine;

namespace AgvTwin
{
    public static class TwinMaterials
    {
        public static Shader LitShader()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Diffuse");
            return shader;
        }

        public static Shader UnlitShader()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            return shader;
        }

        public static Material Lit(Color color)
        {
            return Lit(color, 0f, 0.35f);
        }

        public static Material Lit(Color color, float metallic, float smoothness)
        {
            Material material = new Material(LitShader());
            SetColor(material, color);
            SetSurface(material, metallic, smoothness);
            return material;
        }

        public static Material Unlit(Color color)
        {
            Material material = new Material(UnlitShader());
            SetColor(material, color);
            return material;
        }

        public static Material Emissive(Color color, float intensity)
        {
            Material material = new Material(LitShader());
            Color baseColor = new Color(color.r * 0.82f, color.g * 0.82f, color.b * 0.82f, 1f);
            SetColor(material, baseColor);
            SetSurface(material, 0f, 0.25f);
            if (material.HasProperty("_EmissionColor"))
            {
                material.SetColor(
                    "_EmissionColor",
                    new Color(color.r * intensity, color.g * intensity, color.b * intensity, 1f)
                );
            }
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            return material;
        }

        public static void SetColor(Material material, Color color)
        {
            if (material == null) return;
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            material.color = color;
        }

        public static void SetSurface(Material material, float metallic, float smoothness)
        {
            if (material == null) return;
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", metallic);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", smoothness);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", smoothness);
        }
    }
}
