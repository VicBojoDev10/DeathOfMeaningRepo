using System;
using System.Collections;
using TDOM.Unity.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.Video;

namespace TDOM.Unity.Flow
{
    public sealed class CinematicaVideo : MonoBehaviour
    {
        [SerializeField]
        private VideoClip[] _clips = new VideoClip[0];

        [SerializeField]
        private VideoPlayer _reproductor;

        [SerializeField]
        private RawImage _pantalla;

        [SerializeField]
        private CanvasGroup _negro;

        [SerializeField]
        private SkipCutsceneButton _prefabBotonSaltar;

        [SerializeField, Min(0.01f)]
        private float _duracionFade = 0.6f;
        private RenderTexture _texturaGenerada;
        private SkipCutsceneButton _botonSaltar;
        private bool _reproduciendo;

        public event Action ReproduccionTerminada;
        public event Action SolicitudSaltar;

        public double Duracion
        {
            get
            {
                double total = 0d;
                foreach (var clip in ObtenerClips())
                    if (clip != null)
                        total += clip.length;
                return total;
            }
        }

        public float DuracionFade => _duracionFade;

        private void Update()
        {
            if (!_reproduciendo || _botonSaltar == null)
                return;

            bool mantener = Gamepad.current != null && Gamepad.current.buttonEast.isPressed;
            _botonSaltar.ActualizarProgreso(mantener);
        }

        private void Awake()
        {
            if (_reproductor == null)
                _reproductor = GetComponentInChildren<VideoPlayer>(true);
            if (_pantalla == null)
                _pantalla = GetComponentInChildren<RawImage>(true);
            if (_negro == null)
                _negro = GetComponentInChildren<CanvasGroup>(true);
            if (_pantalla != null && _reproductor != null)
            {
                if (_reproductor.targetTexture == null)
                {
                    _texturaGenerada = new RenderTexture(1920, 1080, 0)
                    {
                        name = $"{gameObject.name}_VideoTexture",
                    };
                    _texturaGenerada.Create();
                    _reproductor.targetTexture = _texturaGenerada;
                }

                _reproductor.renderMode = VideoRenderMode.RenderTexture;
                _reproductor.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
                _reproductor.playOnAwake = false;
                _pantalla.texture = _reproductor.targetTexture;
            }

            if (_negro != null)
            {
                _negro.alpha = 0f;
                _negro.blocksRaycasts = false;
            }
            if (_pantalla != null)
                _pantalla.enabled = false;

            if (_prefabBotonSaltar == null)
                Debug.LogError($"[CinematicaVideo] '{name}' no tiene asignado SkipCutsceneButton.");

            ResolverBotonSaltar();
        }

        public void Reproducir(double desfase)
        {
            Detener();
            ResolverBotonSaltar();
            _botonSaltar?.Configurar(() => SolicitudSaltar?.Invoke());
            _botonSaltar?.Mostrar(true);
            _reproduciendo = true;
            Debug.Log(
                $"[CinematicaVideo] Reproduciendo video en '{name}'. UI de salto: "
                    + (_botonSaltar != null ? "visible" : "no disponible")
                    + "."
            );
            StartCoroutine(ReproducirSecuencia(desfase));
        }

        private void ResolverBotonSaltar()
        {
            var ui = UiManager.Instance;
            if (ui != null)
            {
                if (_botonSaltar == null)
                    _botonSaltar = ui.ObtenerVentana(SkipCutsceneButton.Id) as SkipCutsceneButton;
                if (_botonSaltar == null && _prefabBotonSaltar != null)
                {
                    _botonSaltar = Instantiate(_prefabBotonSaltar);
                    _botonSaltar.Initialize();
                }
                if (_botonSaltar != null)
                    ui.RegistrarVentana(_botonSaltar);
            }
            else if (_botonSaltar == null && _prefabBotonSaltar != null)
            {
                _botonSaltar = Instantiate(_prefabBotonSaltar);
                _botonSaltar.Initialize();
                Debug.LogWarning(
                    "[CinematicaVideo] UiManager no está activo; se mostrará el botón en su propio Canvas."
                );
            }

            if (_botonSaltar == null && _prefabBotonSaltar == null)
                Debug.LogError("[CinematicaVideo] Falta asignar el prefab SkipCutsceneButton.");
        }

        private VideoClip[] ObtenerClips()
        {
            if (_clips != null && _clips.Length > 0)
                return _clips;
            return _reproductor != null && _reproductor.clip != null
                ? new[] { _reproductor.clip }
                : Array.Empty<VideoClip>();
        }

        public void Detener()
        {
            _reproduciendo = false;
            StopAllCoroutines();
            if (_reproductor != null)
                _reproductor.Stop();
            if (_pantalla != null)
                _pantalla.enabled = false;
            _reproduciendo = false;
            _botonSaltar?.Mostrar(false);
        }

        public void Desvanecer()
        {
            Detener();
            StartCoroutine(Fundir(0f));
        }

        private IEnumerator ReproducirSecuencia(double desfase)
        {
            yield return Fundir(1f);
            double restante = desfase;
            foreach (var clip in ObtenerClips())
            {
                if (clip == null)
                    continue;
                if (restante >= clip.length)
                {
                    restante -= clip.length;
                    continue;
                }
                yield return ReproducirClip(clip, restante);
                restante = 0d;
            }
            if (_pantalla != null)
                _pantalla.enabled = false;
            _botonSaltar?.Mostrar(false);
            ReproduccionTerminada?.Invoke();
        }

        private IEnumerator ReproducirClip(VideoClip clip, double desde)
        {
            if (_reproductor == null || _pantalla == null)
                yield break;

            _reproductor.clip = clip;
            _reproductor.Prepare();
            float espera = 0f;
            while (!_reproductor.isPrepared && espera < 10f)
            {
                espera += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!_reproductor.isPrepared)
            {
                Debug.LogError($"[CinematicaVideo] No se pudo preparar el video '{clip.name}'.");
                yield break;
            }

            _reproductor.time = desde;
            _reproductor.Play();
            _pantalla.enabled = true;
            while (_reproductor.isPlaying)
                yield return null;
            _reproductor.Stop();
        }

        private IEnumerator Fundir(float destino)
        {
            if (_negro == null)
                yield break;
            float inicio = _negro.alpha;
            for (float t = 0f; t < _duracionFade; t += Time.unscaledDeltaTime)
            {
                _negro.alpha = Mathf.Lerp(inicio, destino, t / _duracionFade);
                yield return null;
            }
            _negro.alpha = destino;
        }

        private void OnDestroy()
        {
            if (_texturaGenerada == null)
                return;
            _texturaGenerada.Release();
            Destroy(_texturaGenerada);
        }
    }
}
