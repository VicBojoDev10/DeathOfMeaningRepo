using System;
using System.Collections;
using System.Collections.Generic;
using TDOM.Gameplay.Core;
using TDOM.Unity;
using TDOM.Unity.Combat;
using TDOM.Unity.Player;
using TDOM.Unity.UI;
using Unity.Cinemachine;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using UnityEngine.Video;

namespace TDOM.Unity.Flow
{
    public class CinematicDirector : NetworkBehaviour
    {
        [Serializable]
        private struct EntradaCatalogo
        {
            public string Id;
            public PlayableDirector Director;
            public CinemachineCamera CamaraDeSalida;
        }

        private const string PrefijoCinematicaDeFase = "fase_";
        private const string IdFaseTres = "fase_3";
        private const string IdFaseCuatro = "fase_4";
        private const string IdFaseCinco = "fase_5";
        private const float AlphaTransparente = 0f;
        private const float AlphaNegro = 1f;
        private const float AnchoPanelDebug = 200f;
        private const float AltoBotonDebug = 30f;
        private const float MargenDebug = 10f;

        [Header("Catálogo")]
        [SerializeField]
        private EntradaCatalogo[] _catalogo;

        [Header("Fade")]
        [SerializeField]
        private CanvasGroup _fade;

        [SerializeField]
        private float _duracionFade = 0.4f;

        [Header("Salida con blend")]
        [SerializeField]
        private int _prioridadCamaraDeSalida = 100;

        [SerializeField, Min(0f)]
        private float _margenEsperaBlend = 0.5f;

        [Header("HUD")]
        [SerializeField]
        private UIWindow _gameplayUI;

        [Header("Cinemática final en video")]
        [Tooltip("Si no se asigna, se busca CinematicaVideo en BossfightEndingSequence.")]
        [SerializeField]
        private CinematicaVideo _videoFinal;

        [Header("Jefe")]
        [SerializeField]
        private bool _reproducirEnCambioDeFase;

        [SerializeField]
        private Transform _encuadreFaseTres;

        [SerializeField]
        private Transform _encuadreFaseCuatro;

        [SerializeField]
        private Transform _encuadreFaseCinco;

        [Header("Debug")]
        [SerializeField]
        private bool _mostrarDebugUI = true;

        [SerializeField]
        private string _idPrueba = "prueba";

        private readonly Dictionary<string, EntradaCatalogo> _entradas = new();
        private GameFlowStateMachine _flujo;
        private PlayableDirector _directorActual;
        private ICinematicExit _salidaActual;
        private BossController _jefe;
        private Coroutine _secuencia;
        private bool _reproduciendo;
        private string _cinematicaPendiente;
        private bool _esperarFinCinematicaFinal;
        private bool _esperarFinVideoFinal;
        private double _finFadeVideoFinal;

        public event Action CinematicaFinalServidorTerminada;

        public EstadoFlujo Estado => _flujo.Estado;
        public bool EnGameplay => _flujo.Estado == EstadoFlujo.Gameplay;

        private void Awake()
        {
            foreach (var entrada in _catalogo)
                _entradas[entrada.Id] = entrada;

            ResolverVideoFinal();

            RepararBindingsTimelines();
            _flujo = new GameFlowStateMachine(_duracionFade * 2f);
            _flujo.Cambio += AlCambiarEstado;
            FijarFade(AlphaTransparente);
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer)
                return;

            BossController.ObservarJefe(NetworkManager, AlSpawnearJefe);
        }

        public override void OnNetworkDespawn()
        {
            PausaMinionsActivos.EstablecerPausaCinematica(NetworkManager, false);
            BossController.DejarDeObservarJefe(AlSpawnearJefe);
            DesuscribirJefe();
        }

        private void Update()
        {
            _flujo.Tick(Time.deltaTime);
            if (
                IsServer
                && _esperarFinCinematicaFinal
                && !_reproduciendo
                && _flujo.Estado == EstadoFlujo.Gameplay
            )
            {
                _esperarFinCinematicaFinal = false;
                CinematicaFinalServidorTerminada?.Invoke();
            }

            if (IsServer && _esperarFinVideoFinal)
            {
                if (_finFadeVideoFinal > 0d && Time.unscaledTimeAsDouble >= _finFadeVideoFinal)
                {
                    _esperarFinVideoFinal = false;
                    _finFadeVideoFinal = 0d;
                    CinematicaFinalServidorTerminada?.Invoke();
                }
            }

            if (_reproduciendo && EsTransicionVisual(_flujo.IdActual) && _directorActual != null)
                _jefe?.MostrarTransicionCinematica(
                    (float)(_directorActual.time / _directorActual.duration)
                );

            if (IsServer && !string.IsNullOrEmpty(_cinematicaPendiente) && EnGameplay)
            {
                string idPendiente = _cinematicaPendiente;
                _cinematicaPendiente = null;
                Debug.Log(
                    $"[CinematicDirector] Reproduciendo cinemática pendiente '{idPendiente}'."
                );
                Reproducir(idPendiente);
            }

            if (IsServer && _reproduciendo && SecuenciaTerminada())
            {
                _reproduciendo = false;
                TerminarRpc();
            }
        }

        public void Reproducir(string id)
        {
            if (!IsServer)
                return;

            if (!EnGameplay)
            {
                Debug.LogWarning(
                    $"[CinematicDirector] No se puede iniciar '{id}' en estado {_flujo.Estado}."
                );
                return;
            }

            if (!_entradas.TryGetValue(id, out var entrada) || entrada.Director == null)
            {
                Debug.LogWarning(
                    $"[CinematicDirector] No hay cinemática configurada con id '{id}'"
                );
                return;
            }

            ReproducirRpc(id);
        }

        public bool ReproducirFinal(string id)
        {
            ResolverVideoFinal();
            if (!IsServer || !EnGameplay || _esperarFinVideoFinal || _esperarFinCinematicaFinal)
                return false;

            if (_videoFinal != null && _videoFinal.Duracion > 0d)
            {
                _esperarFinVideoFinal = true;
                _finFadeVideoFinal = 0d;
                IniciarVideoFinalRpc(NetworkManager.ServerTime.Time);
                return true;
            }

            if (!_entradas.TryGetValue(id, out var entrada) || entrada.Director == null)
                return false;

            _esperarFinCinematicaFinal = true;
            Reproducir(id);
            return true;
        }

        private void ResolverVideoFinal()
        {
            if (_videoFinal == null)
            {
                foreach (
                    var objeto in FindObjectsByType<Transform>(
                        FindObjectsInactive.Include,
                        FindObjectsSortMode.None
                    )
                )
                {
                    if (objeto.name != "BossfightEndingSequence")
                        continue;

                    _videoFinal = objeto.GetComponentInChildren<CinematicaVideo>(true);
                    if (
                        _videoFinal == null
                        && objeto.GetComponentInChildren<VideoPlayer>(true) != null
                    )
                        _videoFinal = objeto.gameObject.AddComponent<CinematicaVideo>();
                    break;
                }
            }

            if (_videoFinal != null)
                _videoFinal.ReproduccionTerminada -= AlTerminarVideoFinal;
            if (_videoFinal != null)
                _videoFinal.SolicitudSaltar -= SolicitarSaltarVideoFinal;
            if (_videoFinal != null)
                _videoFinal.ReproduccionTerminada += AlTerminarVideoFinal;
            if (_videoFinal != null)
                _videoFinal.SolicitudSaltar += SolicitarSaltarVideoFinal;
        }

        private void AlTerminarVideoFinal()
        {
            FinalizarVideoFinalEnServidor();
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void IniciarVideoFinalRpc(double horaInicio)
        {
            if (_videoFinal == null)
                ResolverVideoFinal();
            if (_videoFinal == null)
            {
                Debug.LogError(
                    "[CinematicDirector] Falta CinematicaVideo en BossfightEndingSequence."
                );
                return;
            }

            double desfase = Math.Max(0d, NetworkManager.ServerTime.Time - horaInicio);
            GlobalGameManager.Instance?.DetenerMusicaPartida();
            _videoFinal.Reproducir(desfase);
            AplicarControlLocal(false);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void TerminarVideoFinalRpc()
        {
            _videoFinal?.Desvanecer();
            AplicarControlLocal(true);
        }

        private void SolicitarSaltarVideoFinal()
        {
            if (IsServer)
                FinalizarVideoFinalEnServidor();
            else
                SolicitarSaltarVideoFinalRpc();
        }

        [Rpc(SendTo.Server, RequireOwnership = false)]
        private void SolicitarSaltarVideoFinalRpc() => FinalizarVideoFinalEnServidor();

        private void FinalizarVideoFinalEnServidor()
        {
            if (!IsServer || !_esperarFinVideoFinal || _finFadeVideoFinal > 0d)
                return;

            Debug.Log("[CinematicDirector] Video final saltado por el jugador.");
            TerminarVideoFinalRpc();
            _finFadeVideoFinal = Time.unscaledTimeAsDouble + _videoFinal.DuracionFade;
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void ReproducirRpc(string id)
        {
            if (!_entradas.TryGetValue(id, out var entrada))
            {
                Debug.LogWarning(
                    $"[CinematicDirector] No existe la entrada '{id}' en este cliente."
                );
                return;
            }

            _salidaActual?.Cancelar();
            if (
                EsTransicionVisual(id)
                && BossController.TryEncontrarSpawneado(NetworkManager, out var jefe)
            )
            {
                _jefe = jefe;
                var encuadre = id switch
                {
                    IdFaseCinco => _encuadreFaseCinco,
                    IdFaseCuatro => _encuadreFaseCuatro,
                    _ => _encuadreFaseTres,
                };
                if (encuadre != null)
                {
                    encuadre.position = jefe.transform.position;
                    if (id == IdFaseCuatro || id == IdFaseCinco)
                        encuadre.rotation = jefe.transform.rotation;
                }
                jefe.MostrarTransicionCinematica(0f);
            }
            _directorActual = entrada.Director;
            _directorActual.Stop();
            _directorActual.time = 0d;
            _salidaActual = CrearSalida(entrada.CamaraDeSalida);
            Debug.Log(
                $"[CinematicDirector] Iniciando '{id}' con director '{_directorActual.name}'."
            );
            _flujo.IniciarCinematicaSincronizada(id);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void TerminarRpc()
        {
            if (EsTransicionVisual(_flujo.IdActual))
                _jefe?.TerminarTransicionCinematica();
            _reproduciendo = false;
            _flujo.TerminarCinematica();
        }

        private void AlCambiarEstado(EstadoFlujo estado)
        {
            PausaMinionsActivos.EstablecerPausaCinematica(
                NetworkManager,
                estado != EstadoFlujo.Gameplay
            );

            if (IsServer && _jefe != null)
                _jefe.Pausar(estado != EstadoFlujo.Gameplay);

            switch (estado)
            {
                case EstadoFlujo.Cinematica:
                    AplicarControlLocal(false);
                    IniciarSecuencia(RutinaEntrada());
                    break;
                case EstadoFlujo.Transicion:
                    IniciarSecuencia(RutinaSalida());
                    break;
                case EstadoFlujo.Gameplay:
                    AplicarControlLocal(true);
                    break;
            }
        }

        private IEnumerator RutinaEntrada()
        {
            yield return FundirA(AlphaNegro);

            JugadorLocal()?.SetCamaraCedida(true);
            _salidaActual.Preparar();
            _directorActual.extrapolationMode = DirectorWrapMode.Hold;
            _directorActual.time = 0d;
            _directorActual.Evaluate();
            _directorActual.Play();
            _reproduciendo = true;
            Debug.Log(
                $"[CinematicDirector] Play '{_directorActual.name}': "
                    + $"state={_directorActual.state}, tiempo={_directorActual.time:F2}/"
                    + $"{_directorActual.duration:F2}, grafo={_directorActual.playableGraph.IsValid()}."
            );

            yield return FundirA(AlphaTransparente);
        }

        private IEnumerator RutinaSalida()
        {
            _flujo.RetenerTransicion();
            try
            {
                if (
                    (_flujo.IdActual == "fase_2" || EsTransicionVisual(_flujo.IdActual))
                    && JugadorLocal()?.CamaraCinematica != null
                )
                    yield return RutinaSalidaACamaraJugador();
                else if (_salidaActual != null)
                    yield return _salidaActual.Salir();
            }
            finally
            {
                _salidaActual = null;
                FijarFade(AlphaTransparente);
                _flujo.LiberarTransicion();
            }
        }

        private IEnumerator RutinaSalidaACamaraJugador()
        {
            var jugador = JugadorLocal();
            var camaraJugador = jugador != null ? jugador.CamaraCinematica : null;
            if (jugador != null)
                jugador.SetCamaraCedida(false);
            if (camaraJugador != null)
                camaraJugador.Priority.Value = _prioridadCamaraDeSalida;

            if (_directorActual != null)
                _directorActual.Stop();
            _directorActual = null;
            _salidaActual?.Cancelar();
            _salidaActual = null;

            yield return null;

            var cerebro =
                camaraJugador != null
                    ? CinemachineCore.FindPotentialTargetBrain(camaraJugador)
                    : null;
            if (cerebro != null)
            {
                float limite = cerebro.DefaultBlend.Time + _margenEsperaBlend;
                float transcurrido = 0f;
                while (cerebro.IsBlending && transcurrido < limite)
                {
                    transcurrido += Time.unscaledDeltaTime;
                    yield return null;
                }
            }

            if (camaraJugador != null && jugador != null)
                camaraJugador.Priority.Value = jugador.PrioridadBaseCamara;
        }

        private void RepararBindingsTimelines()
        {
            var camaraPrincipal = UnityEngine.Camera.main;
            var cerebro =
                camaraPrincipal != null ? camaraPrincipal.GetComponent<CinemachineBrain>() : null;
            foreach (var entrada in _catalogo)
            {
                if (
                    entrada.Director == null
                    || entrada.Director.playableAsset is not TimelineAsset timeline
                )
                    continue;

                foreach (var output in timeline.outputs)
                {
                    if (output.sourceObject is CinemachineTrack pistaCamara)
                    {
                        if (cerebro != null)
                            entrada.Director.SetGenericBinding(pistaCamara, cerebro);
                        else
                            Debug.LogWarning(
                                $"[CinematicDirector] No se encontró CinemachineBrain en Main Camera "
                                    + $"para '{entrada.Id}'."
                            );

                        RepararShots(entrada, pistaCamara);
                    }
                    else if (output.sourceObject is AnimationTrack pistaAnimacion)
                    {
                        var animator = AnimatorDeTimeline(entrada.Id);
                        if (animator != null)
                            entrada.Director.SetGenericBinding(pistaAnimacion, animator);
                        else
                            Debug.LogWarning(
                                $"[CinematicDirector] No se encontró el Animator para la pista "
                                    + $"'{pistaAnimacion.name}' de '{entrada.Id}'."
                            );
                    }
                }

                entrada.Director.RebuildGraph();
            }
        }

        private static void RepararShots(EntradaCatalogo entrada, CinemachineTrack pista)
        {
            int indice = 0;
            foreach (var clip in pista.GetClips())
            {
                if (clip.asset is not CinemachineShot shot)
                    continue;

                string nombreCamara = NombreCamaraTimeline(entrada.Id, indice++);
                var objetoCamara = GameObject.Find(nombreCamara);
                var camara =
                    objetoCamara != null ? objetoCamara.GetComponent<CinemachineCamera>() : null;
                if (camara != null)
                    entrada.Director.SetReferenceValue(shot.VirtualCamera.exposedName, camara);
                else
                    Debug.LogWarning(
                        $"[CinematicDirector] No se encontró la cámara '{nombreCamara}' "
                            + $"para el shot de '{entrada.Id}'."
                    );
            }
        }

        private static bool EsTransicionVisual(string id) =>
            id == IdFaseTres || id == IdFaseCuatro || id == IdFaseCinco;

        private static string NombreCamaraTimeline(string id, int indice) =>
            id switch
            {
                "prueba" => indice == 0 ? "CamCinematicaPrueba" : "CamCinematicaJugadores",
                "fase_2" => indice == 0 ? "CamFaseCerca" : "CamFaseLejos",
                IdFaseTres => indice == 0 ? "CamFase3Runa" : "CamFase3Imponente",
                IdFaseCinco => indice == 0 ? "CamFase5Ascenso" : "CamFase5Corona",
                IdFaseCuatro => indice switch
                {
                    0 => "CamFase4Ruptura",
                    1 => "CamFase4Orbita",
                    _ => "CamFase4Absorcion",
                },
                _ => string.Empty,
            };

        private static Animator AnimatorDeTimeline(string id) =>
            id switch
            {
                "prueba" => GameObject.Find("PivoteOrbita")?.GetComponent<Animator>(),
                "fase_2" => GameObject.Find("CamFaseCerca")?.GetComponent<Animator>(),
                _ => null,
            };

        private ICinematicExit CrearSalida(CinemachineCamera camaraDeSalida) =>
            camaraDeSalida != null
                ? new BlendCinematicExit(
                    camaraDeSalida,
                    _prioridadCamaraDeSalida,
                    _margenEsperaBlend,
                    DetenerDirector
                )
                : new FadeCinematicExit(FundirA, DetenerDirector);

        private void DetenerDirector()
        {
            if (_directorActual != null)
                _directorActual.Stop();
            _directorActual = null;
            JugadorLocal()?.SetCamaraCedida(false);
        }

        private IEnumerator FundirA(float objetivo)
        {
            if (_fade == null)
                yield break;

            float inicio = _fade.alpha;
            float transcurrido = 0f;
            while (transcurrido < _duracionFade)
            {
                transcurrido += Time.deltaTime;
                _fade.alpha = Mathf.Lerp(inicio, objetivo, transcurrido / _duracionFade);
                yield return null;
            }
            _fade.alpha = objetivo;
        }

        private void IniciarSecuencia(IEnumerator rutina)
        {
            if (_secuencia != null)
                StopCoroutine(_secuencia);

            _secuencia = StartCoroutine(rutina);
        }

        private void FijarFade(float alpha)
        {
            if (_fade == null)
                return;

            _fade.alpha = alpha;
            _fade.blocksRaycasts = false;
            _fade.interactable = false;
        }

        private bool SecuenciaTerminada() =>
            _directorActual != null && _directorActual.time >= _directorActual.duration;

        private void AplicarControlLocal(bool activo)
        {
            JugadorLocal()?.SetControlCinematica(!activo);

            var hud = UiManager.Instance?.GetGameplayWindow() as IGameplayHud;
            if (hud != null)
                hud.SetHudVisible(activo);
            else if (_gameplayUI is IGameplayHud fallbackHud)
                fallbackHud.SetHudVisible(activo);
        }

        private PlayerRoot JugadorLocal()
        {
            var cliente = NetworkManager.Singleton?.LocalClient;
            if (cliente == null)
                return null;

            foreach (var objeto in cliente.OwnedObjects)
            {
                var jugador = objeto.GetComponent<PlayerRoot>();
                if (jugador != null)
                    return jugador;
            }
            return null;
        }

        private void AlSpawnearJefe(BossController jefe)
        {
            DesuscribirJefe();
            _jefe = jefe;
            _jefe.Pausar(!EnGameplay);

            if (_reproducirEnCambioDeFase)
                _jefe.FaseIniciadaEnServidor += AlCambiarFase;
        }

        private void DesuscribirJefe()
        {
            if (_jefe != null)
                _jefe.FaseIniciadaEnServidor -= AlCambiarFase;
            _jefe = null;
        }

        private void AlCambiarFase(int anterior, int actual)
        {
            string id = PrefijoCinematicaDeFase + actual;
            Debug.Log(
                $"[CinematicDirector] Boss cambió de fase {anterior} -> {actual}; "
                    + $"servidor={IsServer}, estado={_flujo.Estado}, cinemática='{id}'."
            );
            if (!_entradas.ContainsKey(id))
                return;
            if (!IsServer)
                return;

            if (!EnGameplay)
            {
                _cinematicaPendiente = id;
                return;
            }
            Reproducir(id);
        }

        private void OnGUI()
        {
            if (!Application.isEditor || !_mostrarDebugUI || !IsServer || !IsSpawned)
                return;

            var area = new Rect(
                Screen.width - AnchoPanelDebug - MargenDebug,
                MargenDebug,
                AnchoPanelDebug,
                AltoBotonDebug
            );

            if (GUI.Button(area, "Probar cinemática"))
                Reproducir(_idPrueba);
            area.y += AltoBotonDebug + MargenDebug;
            if (GUI.Button(area, "Probar fase 2"))
                Reproducir("fase_2");
        }
    }
}
