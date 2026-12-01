using UnityEngine;

namespace TDOM.Data
{
    [CreateAssetMenu(fileName = "GuiaTutorialProfile", menuName = "TDOM/Guia Tutorial Profile")]
    public sealed class GuiaTutorialProfile : ScriptableObject
    {
        [Header("Cuándo aparece")]
        [Min(0f)]
        public float RadioVisible = 35f;

        [Min(0f)]
        public float TiempoParaInsistir = 12f;

        [Header("Botón")]
        public string IconoGolpe = "<sprite name=\"ps\">";

        public string IconoDisparo = "L2 + R2";

        public string IconoGancho = "L2 + R2";

        public string IconoGanchoZendre = "L2 + R1";

        [Min(0f)]
        public float AlturaIcono = 2.2f;

        [Min(0f)]
        public float AdelantoIcono = 1f;

        [Min(0.01f)]
        public float EscalaIcono = 1f;

        [Min(1f)]
        public float EscalaInsistente = 1.6f;

        [Min(0f)]
        public float FrecuenciaPulso = 2.5f;

        [Range(0f, 1f)]
        public float AmplitudPulso = 0.12f;

        [Header("Flecha al insistir")]
        public string Flecha = "▼";

        [Min(0f)]
        public float AlturaFlecha = 1f;

        [Min(0f)]
        public float AmplitudRebote = 0.35f;

        [Header("Brillo")]
        [ColorUsage(false, true)]
        public Color ColorAyla = new Color(1f, 0.3f, 0.3f);

        [ColorUsage(false, true)]
        public Color ColorZendre = new Color(0.3f, 0.65f, 1f);

        [Min(0f)]
        public float IntensidadBrillo = 6f;

        [Min(0f)]
        public float RangoBrillo = 5f;
    }
}
