using System;
using TMPro;
using TDOM.Unity;
using TDOM.Unity.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace TDOM.Unity.Flow
{
    /// <summary>Prompt local que requiere mantener Círculo durante cinco segundos.</summary>
    public sealed class SkipCutsceneButton : UIWindow
    {
        public const string Id = "skipcutsceneui";
        private const float DuracionParaSaltar = 5f;

        [SerializeField]
        private Image _relleno;

        [SerializeField]
        private TMP_Text _texto;

        private Action _alCompletar;
        private float _progreso;
        private bool _completado;
        private bool _inicializado;

        private void Awake()
        {
            if (_relleno == null)
            {
                foreach (var imagen in GetComponentsInChildren<Image>(true))
                    if (imagen.gameObject.name == "CircleButton")
                    {
                        _relleno = imagen;
                        break;
                    }
            }
            if (_texto == null)
                _texto = GetComponentInChildren<TMP_Text>(true);

            if (_relleno != null)
            {
                _relleno.type = Image.Type.Filled;
                _relleno.fillMethod = Image.FillMethod.Radial360;
                _relleno.fillAmount = 0f;
            }
            if (_texto != null)
                _texto.text = "Mantén ○ para saltar";
        }

        public override void Initialize()
        {
            if (_inicializado)
                return;
            _inicializado = true;
            base.Initialize();
        }

        public void Configurar(Action alCompletar)
        {
            _alCompletar = alCompletar;
            _progreso = 0f;
            _completado = false;
            if (_relleno != null)
                _relleno.fillAmount = 0f;
            gameObject.SetActive(false);
        }

        public void Mostrar(bool mostrar)
        {
            if (mostrar && _completado)
            {
                _progreso = 0f;
                _completado = false;
                if (_relleno != null)
                    _relleno.fillAmount = 0f;
            }

            if (mostrar)
            {
                var ui = UiManager.Instance;
                if (ui != null)
                {
                    ui.RegistrarVentana(this);
                }
                // Activar directamente el Canvas raíz evita que una ventana HUD o una
                // transición del UiManager lo deje oculta encima del VideoPlayer.
                if (canvas != null)
                {
                    canvas.gameObject.SetActive(true);
                    canvas.enabled = true;
                    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    canvas.overrideSorting = true;
                    canvas.sortingOrder = short.MaxValue;
                }
                transform.localScale = Vector3.one;
                if (canvasGroup != null)
                    canvasGroup.alpha = 1f;
                SetInteractable(false);
            }
            else
            {
                _progreso = 0f;
                if (_relleno != null)
                    _relleno.fillAmount = 0f;
                var ui = UiManager.Instance;
                if (ui != null)
                    ui.RegistrarVentana(this);
                if (canvas != null)
                    canvas.gameObject.SetActive(false);
            }
        }

        public void ActualizarProgreso(bool mantener)
        {
            if (_completado)
                return;

            if (mantener)
                _progreso = Mathf.Min(DuracionParaSaltar, _progreso + Time.unscaledDeltaTime);
            else
                _progreso = 0f;

            if (_relleno != null)
                _relleno.fillAmount = _progreso / DuracionParaSaltar;

            if (_progreso < DuracionParaSaltar)
                return;

            _completado = true;
            Debug.Log("[SkipCutsceneButton] Se completó el gesto de mantener Círculo.");
            _alCompletar?.Invoke();
        }
    }
}
