using System;
using System.Collections;
using System.Collections.Generic;
using TDOM.Contracts;
using TDOM.Data;
using TDOM.Gameplay.Camera;
using TDOM.Gameplay.Core;
using TDOM.Gameplay.Locomotion;
using TDOM.Gameplay.Vfx;
using TDOM.Unity;
using TDOM.Unity.Audio;
using TDOM.Unity.Camera;
using TDOM.Unity.Combat;
using TDOM.Unity.Input;
using TDOM.Unity.Level;
using TDOM.Unity.Locomotion;
using TDOM.Unity.Settings;
using TDOM.Unity.Vfx;
using Unity.Cinemachine;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace TDOM.Unity.Player
{
    public partial class PlayerRoot : NetworkBehaviour, IDamageable
    {
        public readonly struct CooldownValues
        {
            public float Dash { get; }
            public float Gancho { get; }

            public CooldownValues(float dash, float gancho)
            {
                Dash = dash;
                Gancho = gancho;
            }
        }

        [SerializeField]
        private CharacterDefinition _definition;

        [SerializeField]
        private PlayerMotor _motor;
        private PlayerLocomotion _locomocion;
        private ZendrePlayerLocomotionAnimator _zendreLocomotionAnimator;

        [SerializeField]
        private PlayerCameraRig _camera;
        private LookResolver _look;
        private FacingResolver _facing;
        private LockOnResolver _fijacion;
        private LockOnSwitcher _cambioDeFijacion;
        private readonly List<LockOnCandidate> _candidatosFijacion = new List<LockOnCandidate>();

        [SerializeField]
        private PlayerInputReader _inputReader;

        private BarreraVisual _barreraVisual;
        private bool _barreraGolpeadaDesdeActivacion;

        private AnchorLauncher _anchorLauncher;

        private PlayerCombat _combat;
        private SfxCombate _sfxCombate;
        private SelloSaltoJugador _selloSalto;
        private readonly InputSnapshot _inputSinControlDuranteEscalada = new InputSnapshot();

        private AylaPlayerLocomotionAnimator _aylaAnimator;

        [SerializeField]
        private GrappleVisual _grappleVisual;

        [SerializeField]
        private VfxDash _vfxDash;

        [SerializeField]
        private SfxLocomocion _sfxLocomocion;

        private bool _enSueloAntesDelDash;

        [SerializeField]
        private VfxEmbestidaLanzador _vfxEmbestida;

        [SerializeField]
        private DestelloGolpe _destelloGolpe;

        [SerializeField]
        private VfxRed _vfxRed;

        [SerializeField]
        private VfxBase _vfxGancho;

        [SerializeField]
        private Transform _origenVfxGancho;

        [SerializeField]
        private VfxBase _vfxSalto;

        [SerializeField]
        private VfxBase _vfxAterrizaje;

        [SerializeField]
        private float _velocidadMinimaVfxAterrizaje = 6f;

        [SerializeField]
        private float _distanciaVfxAlSuelo = 2f;

        [SerializeField]
        private float _alturaRayoVfxSuelo = 1f;

        [SerializeField]
        private float _separacionVfxDelSuelo = 0.05f;

        private DetectorSaltoAterrizaje _detectorVfxSalto;

        private const int MaximoImpactosSueloVfx = 8;
        private readonly RaycastHit[] _impactosSueloVfx = new RaycastHit[MaximoImpactosSueloVfx];

        [SerializeField]
        private VfxBase _vfxDobleSalto;

        [SerializeField]
        private Transform _origenVfxDobleSalto;

        [SerializeField]
        private float _sensitivity = 120f;

        private const float MultiplicadorSensibilidadGancho = 0.35f;
        private bool _ganchoActivoPrevio;
        private float _mantenerOrientacionGanchoHasta;
        private bool _hayYawObjetivoGancho;
        private float _yawObjetivoGancho;
        private float _velocidadYawGancho;

        private BossController _jefe;

        [Header("Retroceso al recibir daño del jefe")]
        [SerializeField, Min(0f)]
        private float _distanciaRetrocesoJefe = 4f;

        [SerializeField, Min(0f)]
        private float _alturaRetrocesoJefe = 0.6f;

        [SerializeField, Min(0.01f)]
        private float _duracionRetrocesoJefe = 0.3f;

        [SerializeField, Min(0f)]
        private float _inmunidadRetrocesoJefe = 0.35f;
        private float _siguienteRetrocesoJefe;
        private float _vulnerablePorCapturaHasta;

        [SerializeField]
        private float _alturaMaxima = 80f;

        [Header("Energía al revivir")]
        [SerializeField, Min(0f)]
        private float _esperaRecargaEnergiaAlRevivir = 10f;

        private bool _respawnPorAlturaSolicitado;
        private bool _respawnEnCurso;
        private GameObject _respawnFadeCanvas;
        private CanvasGroup _respawnFade;

        public NetworkVariable<float> Energia = new NetworkVariable<float>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );
        private float _sinEnergiaHasta;
        public bool FaltaEnergiaActiva => Time.unscaledTime < _sinEnergiaHasta;

        public void NotificarFaltaEnergia() => _sinEnergiaHasta = Time.unscaledTime + 0.65f;

        public bool PuedePagarGancho =>
            _anchorLauncher == null
            || _anchorLauncher.Perfil == null
            || _anchorLauncher.Perfil.StaminaCosto <= 0f
            || Energia.Value > 0f;
        private EnergyPool _energyPool;
        public NetworkVariable<bool> BarreraActiva = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );
        public NetworkVariable<bool> BarreraBloqueada = new NetworkVariable<bool>(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );
        private bool _barreraSolicitada;

        public NetworkVariable<double> FinEsperaEnergiaAlRevivir = new NetworkVariable<double>(
            0d,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        public float EsperaEnergiaRestante
        {
            get
            {
                if (NetworkManager == null || !NetworkManager.IsListening)
                    return 0f;
                return Mathf.Max(
                    0f,
                    (float)(FinEsperaEnergiaAlRevivir.Value - NetworkManager.ServerTime.Time)
                );
            }
        }

        public NetworkVariable<float> Vida = new NetworkVariable<float>(
            100f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        public NetworkVariable<PlayerLifeState> EstadoVida = new NetworkVariable<PlayerLifeState>(
            PlayerLifeState.Vivo,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        public NetworkVariable<float> TiempoAbatidoRestante = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        public NetworkVariable<float> ProgresoRevivir = new NetworkVariable<float>(
            0f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        private HealthPool _healthPool;
        private readonly List<HealthPool> _vidasJugadores = new List<HealthPool>();

        private FeedbackDirector _feedback;
        private ArenaEncounterNetwork _arenaEncounter;
        private CharacterIds _characterId = CharacterIds.None;
        private bool _initialSpawnApplied;
        private bool _originResetLogged;
        private Vector3 _initialSpawnPosition;
        private bool _tieneCheckpointTutorial;
        private Vector3 _posicionCheckpointTutorial;
        private Quaternion _rotacionCheckpointTutorial;
        private Vector3 _lastObservedPosition;
        public bool AtaqueActivo =>
            MovimientoBloqueado || ModoPistola || (_combat != null && _combat.AtaqueActivo);
        private bool ModoPistola => _combat != null && _combat.DisparoActivo;
        private bool PuedeApuntar => _definition != null && _definition.Ranged != null;

        // En el aire el combo congela la caida: solo en tierra deja caminar.
        private bool BloqueoPorAtaqueAereo =>
            _combat != null && _combat.MovimientoLimitado && !_locomocion.State.IsGrounded;

        private bool BloqueoAnimacionMovimiento =>
            (
                _characterId == CharacterIds.Zendre
                && _zendreLocomotionAnimator != null
                && _zendreLocomotionAnimator.AnimationMovementLocked
            )
            || (
                _characterId == CharacterIds.Ayla
                && _aylaAnimator != null
                && _aylaAnimator.AnimationMovementLocked
            );

        private bool MovimientoBloqueado =>
            (_combat != null && _combat.BloqueaMovimiento)
            || (_anchorLauncher != null && _anchorLauncher.AnclaActiva)
            || BloqueoAnimacionMovimiento;

        public CharacterIds CharacterId => _characterId;
        public float CostoEnergiaPendiente => _combat != null ? _combat.CostoCargaPendiente : 0f;
        private BarrierProfile BarreraPerfil => _definition != null ? _definition.Barrier : null;

        public void EmpujarPorCombo(
            float adelante,
            float arriba,
            float duracion,
            bool saltarAunqueEsteEnSuelo = false
        )
        {
            if (_motor == null)
                return;

            bool enElAire = _locomocion != null && !_locomocion.State.IsGrounded;
            _motor.Empujar(
                transform.forward,
                adelante,
                enElAire || saltarAunqueEsteEnSuelo ? arriba : 0f,
                duracion
            );
        }

        public void EmpujarDesdeServidor(
            Vector3 direccion,
            float distancia,
            float altura,
            float duracion
        )
        {
            if (!IsServer)
                return;

            EmpujarRpc(direccion, distancia, altura, duracion);
        }

        [Rpc(SendTo.Owner)]
        private void EmpujarRpc(Vector3 direccion, float distancia, float altura, float duracion)
        {
            if (_motor != null)
                _motor.Empujar(direccion, distancia, altura, duracion);
        }

        public float EnergiaMaxima => _definition?.Energy != null ? _definition.Energy.Max : 0f;
        public float VidaMaxima => _definition.MaxHealth;
        public float DuracionAbatido => _definition.DownedDuration;
        public float VidaAlRevivir => _definition.ReviveHealth;
        public float DuracionRevivir => _definition.ReviveDuration;
        public float RadioRevivir => _definition.ReviveRadius;
        public float TiempoAbatidoNormalizado =>
            DuracionAbatido > 0f
                ? Mathf.Clamp01(TiempoAbatidoRestante.Value / DuracionAbatido)
                : 0f;
        public bool EstaAbatidoOMuerto =>
            EstadoVida.Value == PlayerLifeState.Abatido
            || EstadoVida.Value == PlayerLifeState.Muerto;
        public event Action DashEmbestidaIniciada;
        public CooldownValues Cooldowns =>
            new CooldownValues(
                _locomocion != null ? _locomocion.CooldownDashNormalizado : 0f,
                _locomocion != null ? _locomocion.CooldownGanchoNormalizado : 0f
            );
        public float CooldownAnclaNormalizado =>
            _anchorLauncher != null ? _anchorLauncher.CooldownAnclaNormalizado : 0f;
        public bool SpawnInicialAplicado => _initialSpawnApplied;
        public Transform CameraTransform => _camera != null ? _camera.CamaraTransform : null;
        public PlayerInputReader InputReader => _inputReader;
        public float GrappleRange => _definition?.Grapple != null ? _definition.Grapple.Range : 30f;
        public float AnchorRange =>
            _anchorLauncher != null && _anchorLauncher.Perfil != null
                ? _anchorLauncher.Perfil.Range
                : 20f;

        public override void OnNetworkSpawn()
        {
            _registroEmbestida = new TDOM.Gameplay.Combat.RegistroEmbestida();
            _arenaEncounter = BuscarEncuentroArena();
            _zendreLocomotionAnimator = GetComponent<ZendrePlayerLocomotionAnimator>();
            _anchorLauncher = GetComponentInChildren<AnchorLauncher>();
            _combat = GetComponentInChildren<PlayerCombat>();
            _sfxCombate = GetComponentInChildren<SfxCombate>();
            _selloSalto = GetComponent<SelloSaltoJugador>();
            _aylaAnimator = GetComponentInChildren<AylaPlayerLocomotionAnimator>();
            _look = CrearLookResolver(transform.eulerAngles.y);
            if (IsOwner)
                CameraSettingsService.SensibilidadCambiada += OnSensibilidadCambiada;
            _locomocion = new PlayerLocomotion(_definition);
            _facing = new FacingResolver(_definition.Movement.TurnSpeed, transform.eulerAngles.y);
            _fijacion = new LockOnResolver(CrearAjustesFijacion(_camera.Config));
            _cambioDeFijacion = new LockOnSwitcher(CrearAjustesCambioDeFijacion(_camera.Config));
            _camera.gameObject.SetActive(IsOwner);
            _inputReader.enabled = false;

            if (_grappleVisual == null)
                _grappleVisual = GetComponentInChildren<GrappleVisual>();

            if (_vfxDash == null)
                _vfxDash = GetComponentInChildren<VfxDash>();

            if (_sfxLocomocion == null)
                _sfxLocomocion = GetComponentInChildren<SfxLocomocion>();

            if (_vfxEmbestida == null)
                _vfxEmbestida = GetComponentInChildren<VfxEmbestidaLanzador>();

            if (_destelloGolpe == null)
                _destelloGolpe = GetComponentInChildren<DestelloGolpe>();

            if (_vfxRed == null)
                _vfxRed = GetComponentInChildren<VfxRed>();

            _detectorVfxSalto = new DetectorSaltoAterrizaje(_velocidadMinimaVfxAterrizaje);

            if (IsServer && _definition != null && _definition.Energy != null)
            {
                _energyPool = new EnergyPool(
                    _definition.Energy.Max,
                    _definition.Energy.RegenPerSecond,
                    _definition.Energy.DrainPerSecondDowned,
                    _definition.Energy.RegenDelayAfterSpend
                );
                Energia.Value = _energyPool.Current;
            }

            if (IsServer)
            {
                _healthPool = new HealthPool(VidaMaxima, DuracionAbatido);
                SincronizarVidaEnRed();
                BossController.ObservarJefe(NetworkManager, OnBossSpawned);
            }

            EstadoVida.OnValueChanged += OnEstadoVidaChanged;
            Vida.OnValueChanged += OnVidaChanged;
            AplicarEstadoVida();
            if (IsServer)
                BuscarEncuentroArena()?.NotificarEstadoVida(this, EstadoVida.Value);

            _characterId = GetCharacterId();
            if (_characterId == CharacterIds.Zendre)
            {
                _barreraVisual = GetComponent<BarreraVisual>();
                if (_barreraVisual == null)
                    _barreraVisual = gameObject.AddComponent<BarreraVisual>();
                _barreraVisual.Configurar(BarreraPerfil, () => FraccionEnergia);
                BarreraActiva.OnValueChanged += AlCambiarBarrera;
                _barreraVisual.Mostrar(BarreraActiva.Value);
            }

            if (IsOwner)
            {
                CrearOverlayRespawn();
                _inputReader.ActivarPersonaje(_characterId);
                if (_camera != null)
                    _feedback = _camera.GetComponent<FeedbackDirector>();
                if (_feedback != null && _feedback.Config != null)
                    _locomocion.VelocidadMinimaAterrizaje = _feedback
                        .Config
                        .aterrizajeVelocidadMinima;
            }
        }

        private void OnBossSpawned(BossController jefe)
        {
            _jefe = jefe;
        }

        private bool IntentarEscaladaEnBorde(InputSnapshot input)
        {
            if (
                _definition == null
                || !_definition.CanClimb
                || !_locomocion.PuedeEscalar
                || !input.JumpPressed
                || input.Move.sqrMagnitude <= 0f
                || AtaqueActivo
                || _locomocion.DashActivo
                || _locomocion.GanchoActivo
                || (_anchorLauncher != null && _anchorLauncher.AnclaActiva)
            )
                return false;

            CharacterController controller = _motor != null ? _motor.Controller : null;
            if (controller == null)
                return false;

            Vector3 direccion = _look.YawRotation * new Vector3(input.Move.x, 0f, input.Move.y);
            if (direccion.sqrMagnitude <= 0f)
                return false;

            float distanciaMaxima = _definition.Movement.ClimbApproachDistance;
            if (
                !Physics.Raycast(
                    controller.bounds.center,
                    direccion.normalized,
                    out RaycastHit hit,
                    distanciaMaxima,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore
                )
            )
                return false;

            LedgeClimbAnchor borde = hit.collider.GetComponentInParent<LedgeClimbAnchor>();
            if (borde == null || borde.TopPoint == null || borde.transform.IsChildOf(transform))
                return false;

            return _locomocion.IntentarEscalar(
                hit.distance,
                transform.position,
                borde.TopPoint.position,
                acercandose: true,
                bordeMarcado: true
            );
        }

        private void OnEstadoVidaChanged(PlayerLifeState anterior, PlayerLifeState actual)
        {
            if (IsServer && actual == PlayerLifeState.Abatido)
                _sfxLocomocion?.Downeo();

            if (IsServer && actual == PlayerLifeState.Muerto)
                _sfxCombate?.VozMuerte();

            if (
                IsServer
                && anterior != PlayerLifeState.Vivo
                && actual == PlayerLifeState.Vivo
                && _energyPool != null
            )
            {
                _energyPool.RestoreMaxPreservingCurrent();
                Energia.Value = _energyPool.Current;
                FinEsperaEnergiaAlRevivir.Value =
                    NetworkManager.ServerTime.Time + Mathf.Max(0f, _esperaRecargaEnergiaAlRevivir);
            }

            AplicarEstadoVida();
            BuscarEncuentroArena()?.NotificarEstadoVida(this, actual);
        }

        private ArenaEncounterNetwork BuscarEncuentroArena()
        {
            if (_arenaEncounter != null && _arenaEncounter.IsSpawned)
                return _arenaEncounter;

            if (NetworkManager == null || NetworkManager.SpawnManager == null)
                return null;

            foreach (NetworkObject objeto in NetworkManager.SpawnManager.SpawnedObjectsList)
            {
                if (
                    objeto != null
                    && objeto.IsSpawned
                    && objeto.TryGetComponent(out ArenaEncounterNetwork encuentro)
                )
                {
                    _arenaEncounter = encuentro;
                    return _arenaEncounter;
                }
            }

            _arenaEncounter = null;
            return null;
        }

        private void OnVidaChanged(float anterior, float actual)
        {
            if (IsServer && CurvaDestelloGolpe.EsGolpe(anterior, actual))
                _sfxCombate?.VozDanio();

            if (_destelloGolpe != null && CurvaDestelloGolpe.EsGolpe(anterior, actual))
                _destelloGolpe.Disparar();
        }

        private void AplicarEstadoVida()
        {
            _combat?.EstablecerIncapacitado(EstaAbatidoOMuerto);
            _anchorLauncher?.EstablecerIncapacitado(EstaAbatidoOMuerto);
        }

        public override void OnNetworkDespawn()
        {
            CameraSettingsService.SensibilidadCambiada -= OnSensibilidadCambiada;
            DestruirOverlayRespawn();
            EstadoVida.OnValueChanged -= OnEstadoVidaChanged;
            Vida.OnValueChanged -= OnVidaChanged;
            BarreraActiva.OnValueChanged -= AlCambiarBarrera;
            _arenaEncounter = null;
            _healthPool = null;
            _vidasJugadores.Clear();
            if (IsServer)
            {
                BossController.DejarDeObservarJefe(OnBossSpawned);
                _jefe = null;
            }
        }

        public override void OnDestroy()
        {
            CameraSettingsService.SensibilidadCambiada -= OnSensibilidadCambiada;
            DestruirOverlayRespawn();
            EstadoVida.OnValueChanged -= OnEstadoVidaChanged;
            Vida.OnValueChanged -= OnVidaChanged;
            BarreraActiva.OnValueChanged -= AlCambiarBarrera;
            if (IsServer)
            {
                BossController.DejarDeObservarJefe(OnBossSpawned);
                _jefe = null;
            }
            base.OnDestroy();
        }

        public void EnviarSpawnInicial(Vector3 position, Quaternion rotation)
        {
            if (IsServer)
                AplicarSpawnInicialRpc(position, rotation);
        }

        [Rpc(SendTo.Owner)]
        private void AplicarSpawnInicialRpc(Vector3 position, Quaternion rotation)
        {
            if (!IsOwner)
                return;

            var characterController = GetComponent<CharacterController>();
            bool controllerWasEnabled = characterController != null && characterController.enabled;
            if (controllerWasEnabled)
                characterController.enabled = false;

            try
            {
                var networkTransform = GetComponent<ClientNetworkTransform>();
                if (networkTransform != null)
                {
                    networkTransform.HabilitarAutoridadDelDueño();
                    networkTransform.Teleport(position, rotation, transform.localScale);
                }
                else
                {
                    transform.SetPositionAndRotation(position, rotation);
                }
            }
            finally
            {
                if (controllerWasEnabled)
                    characterController.enabled = true;
            }

            _look = CrearLookResolver(transform.eulerAngles.y);
            _initialSpawnApplied = true;
            _inputReader.enabled = true;
            _initialSpawnPosition = transform.position;
            _lastObservedPosition = transform.position;
            Debug.Log(
                $"[SPAWN][OWNER] client={NetworkManager.LocalClientId} "
                    + $"position={transform.position} rotation={transform.eulerAngles}"
            );
        }

        public void SetControlCinematica(bool activa)
        {
            if (!IsOwner)
                return;

            _inputReader.SetEntradaHabilitada(!activa);
        }

        private float MultiplicadorVelocidadLocomocion =>
            (_combat != null ? _combat.MultiplicadorVelocidadAtaque : 1f)
            * (_selloSalto != null ? _selloSalto.MultiplicadorVelocidad : 1f);

        public AimSolution ResolverApuntado(Vector3 origen) =>
            _camera.ResolverApuntado(origen, out _);

        public AimSolution ResolverApuntado(Vector3 origen, out Collider colliderImpactado) =>
            _camera.ResolverApuntado(origen, out colliderImpactado);

        public void RecibirGolpe()
        {
            if (IsOwner && _feedback != null)
                _feedback.OnGolpeRecibido();
        }

        public void RegistrarCheckpointTutorial()
        {
            if (!IsOwner)
                return;

            _posicionCheckpointTutorial = transform.position;
            _rotacionCheckpointTutorial = transform.rotation;
            _tieneCheckpointTutorial = true;
        }

        public bool TryObtenerCheckpointTutorial(out Vector3 position, out Quaternion rotation)
        {
            position = _posicionCheckpointTutorial;
            rotation = _rotacionCheckpointTutorial;
            return _tieneCheckpointTutorial;
        }

        public void LimpiarCheckpointTutorial()
        {
            _tieneCheckpointTutorial = false;
            _posicionCheckpointTutorial = default;
            _rotacionCheckpointTutorial = Quaternion.identity;
        }

        public void RespawnConFundido(Vector3 position, Quaternion rotation)
        {
            if (!IsOwner || _respawnEnCurso)
                return;

            StartCoroutine(RespawnConFundidoRutina(position, rotation));
        }

        public void TeletransportarARespawnArenaDesdeServidor(Vector3 position, Quaternion rotation)
        {
            if (IsServer)
                TeletransportarARespawnArenaRpc(position, rotation);
        }

        [Rpc(SendTo.Owner)]
        private void TeletransportarARespawnArenaRpc(Vector3 position, Quaternion rotation)
        {
            RespawnConFundido(position, rotation);
        }

        private IEnumerator RespawnConFundidoRutina(Vector3 position, Quaternion rotation)
        {
            _respawnEnCurso = true;
            yield return FundirOverlayRespawn(1f, 0.25f);
            Respawn(position, rotation);
            yield return new WaitForSecondsRealtime(0.1f);
            yield return FundirOverlayRespawn(0f, 0.35f);
            _respawnEnCurso = false;
        }

        private IEnumerator FundirOverlayRespawn(float alphaObjetivo, float duracion)
        {
            if (_respawnFade == null)
                yield break;

            float alphaInicial = _respawnFade.alpha;
            float transcurrido = 0f;
            while (transcurrido < duracion && _respawnFade != null)
            {
                transcurrido += Time.unscaledDeltaTime;
                _respawnFade.alpha = Mathf.Lerp(
                    alphaInicial,
                    alphaObjetivo,
                    transcurrido / duracion
                );
                yield return null;
            }

            if (_respawnFade != null)
                _respawnFade.alpha = alphaObjetivo;
        }

        private void CrearOverlayRespawn()
        {
            if (_respawnFadeCanvas != null)
                return;

            _respawnFadeCanvas = new GameObject("RespawnFadeLocal");
            var canvas = _respawnFadeCanvas.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;

            _respawnFade = _respawnFadeCanvas.AddComponent<CanvasGroup>();
            _respawnFade.alpha = 0f;
            _respawnFade.interactable = false;
            _respawnFade.blocksRaycasts = false;

            var imagenObjeto = new GameObject(
                "PantallaNegra",
                typeof(RectTransform),
                typeof(Image)
            );
            imagenObjeto.transform.SetParent(_respawnFadeCanvas.transform, false);
            var rect = imagenObjeto.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var imagen = imagenObjeto.GetComponent<Image>();
            imagen.color = Color.black;
            imagen.raycastTarget = false;
        }

        private void DestruirOverlayRespawn()
        {
            if (_respawnFadeCanvas != null)
                Destroy(_respawnFadeCanvas);

            _respawnFadeCanvas = null;
            _respawnFade = null;
        }

        public void Respawn(Vector3 position, Quaternion rotation)
        {
            if (!IsOwner)
                return;

            BuscarEncuentroArena()?.DesregistrarJugador(this);

            _zendreLocomotionAnimator?.RestablecerBloqueoDanio();

            _locomocion?.Reiniciar();
            _motor?.ResetPlataforma();

            var characterController = GetComponent<CharacterController>();

            bool controllerWasEnabled = characterController != null && characterController.enabled;

            if (controllerWasEnabled)
                characterController.enabled = false;

            try
            {
                var networkTransform = GetComponent<ClientNetworkTransform>();

                if (networkTransform != null)
                {
                    networkTransform.HabilitarAutoridadDelDueño();
                    networkTransform.Teleport(position, rotation, transform.localScale);
                }
                else
                {
                    transform.SetPositionAndRotation(position, rotation);
                }
            }
            finally
            {
                if (controllerWasEnabled)
                    characterController.enabled = true;
            }
        }

        public void SetCamaraCedida(bool cedida)
        {
            if (IsOwner && _camera != null)
                _camera.CederPrioridad(cedida);
        }

        public CinemachineCamera CamaraCinematica => IsOwner ? _camera?.CamaraCinematica : null;

        public int PrioridadBaseCamara => _camera != null ? _camera.PrioridadBase : 0;

        private CharacterIds GetCharacterId()
        {
            if (_definition == null || string.IsNullOrEmpty(_definition.DisplayName))
                return CharacterIds.None;
            if (_definition.DisplayName.Equals("Ayla", System.StringComparison.OrdinalIgnoreCase))
                return CharacterIds.Ayla;
            if (_definition.DisplayName.Equals("Zendre", System.StringComparison.OrdinalIgnoreCase))
                return CharacterIds.Zendre;
            return CharacterIds.None;
        }

        public void RestaurarEnergiaPorCambioDeFase()
        {
            if (!IsServer || _energyPool == null)
                return;

            _energyPool.RestoreMaxOnPhaseChange();
            Energia.Value = _energyPool.Current;
        }

        public void SacudidaCambioDeFase()
        {
            if (IsOwner && _feedback != null)
                _feedback.OnCambioDeFase();
        }

        // Costos de la energia (estamina de Ayla, mana de Zendre) de cada accion de movimiento.
        private float CostoDash => _definition?.Energy != null ? _definition.Energy.DashCost : 0f;

        private float CostoSaltoAereo =>
            _characterId == CharacterIds.Ayla && _definition?.Energy != null
                ? _definition.Energy.AirJumpCost
                : 0f;

        private bool EnergiaAlcanza(float costo) => costo <= 0f || Energia.Value >= costo;

        // El dueno gasta la energia en el servidor, que es quien la lleva.
        private void PedirConsumoDeEnergia(float costo)
        {
            if (costo <= 0f)
                return;

            if (IsServer)
                ConsumirEnergiaEnServidor(costo);
            else
                ConsumirEnergiaRpc(costo);
        }

        [Rpc(SendTo.Server)]
        private void ConsumirEnergiaRpc(float cantidad) => ConsumirEnergiaEnServidor(cantidad);

        public void ConsumirEnergiaEnServidor(float cantidad) =>
            TryConsumirEnergiaEnServidor(cantidad);

        public bool TryConsumirEnergiaEnServidor(float cantidad)
        {
            if (!IsServer || _energyPool == null || cantidad < 0f)
                return false;
            if (cantidad == 0f)
                return true;
            if (_energyPool.TryConsume(cantidad))
            {
                Energia.Value = _energyPool.Current;
                if (_energyPool.Current <= 0f)
                {
                    BarreraBloqueada.Value = true;
                    BarreraActiva.Value = false;
                }
                return true;
            }
            return false;
        }

        public float ConsumirEnergiaParcialEnServidor(float cantidad)
        {
            if (!IsServer || _energyPool == null || cantidad <= 0f)
                return 0f;

            float gasto = Mathf.Min(cantidad, _energyPool.Current);
            if (gasto <= 0f || !_energyPool.TryConsume(gasto))
                return 0f;

            Energia.Value = _energyPool.Current;
            if (_energyPool.Current <= 0f)
            {
                BarreraBloqueada.Value = true;
                BarreraActiva.Value = false;
            }
            return gasto;
        }

        public void ReembolsarEnergiaEnServidor(float cantidad)
        {
            if (!IsServer || _energyPool == null || cantidad <= 0f)
                return;
            _energyPool.Restore(cantidad);
            Energia.Value = _energyPool.Current;
        }

        private void ConsumirCostoBarreraEnServidor(float cantidad)
        {
            if (!IsServer || _energyPool == null || cantidad <= 0f)
                return;
            float gasto = Mathf.Min(cantidad, _energyPool.Current);
            if (_energyPool.TryConsume(gasto))
                Energia.Value = _energyPool.Current;
        }

        private void ConsumirPorcentajeBarreraEnServidor(float porcentaje)
        {
            if (!IsServer || _energyPool == null)
                return;
            float gasto = _energyPool.Max * Mathf.Clamp(porcentaje, 0f, 100f) / 100f;
            ConsumirCostoBarreraEnServidor(gasto);
        }

        private void DispararFeedbackDeLocomocion()
        {
            if (_feedback == null || _locomocion == null)
                return;

            if (_locomocion.DashIniciado)
            {
                switch (_characterId)
                {
                    case CharacterIds.Ayla:
                        _feedback.OnDashAyla();
                        break;
                    case CharacterIds.Zendre:
                        _feedback.OnEmbestidaZendre();
                        break;
                }
            }
            if (_locomocion.SaltoAereo)
                _feedback.OnDobleSalto();
            if (_locomocion.Aterrizaje)
            {
                bool hayOtraAccionDeCamara =
                    _locomocion.DashActivo
                    || _locomocion.SaltoAereo
                    || _locomocion.GanchoActivo
                    || _ganchoActivoPrevio;
                _feedback.OnAterrizajeFuerte(_locomocion.VelocidadImpacto, hayOtraAccionDeCamara);
            }
        }

        private void CapturarContextoVfxDash(float dt)
        {
            _enSueloAntesDelDash = _locomocion.State.IsGrounded;
            if (_vfxDash == null)
                return;

            _vfxDash.Capturar(
                _locomocion.State.IsGrounded,
                _locomocion.Corriendo,
                _combat != null && (_combat.AtaqueActivo || _combat.PuedeCancelarConDash),
                _locomocion.GanchoActivo,
                dt
            );
        }

        private void LanzarVfxDash()
        {
            if (_vfxDash != null)
                _vfxDash.Lanzar(transform.position, _locomocion.State.Velocity, transform.rotation);
        }

        private void ActualizarVfxEmbestida()
        {
            if (_vfxEmbestida == null || _characterId != CharacterIds.Zendre)
                return;

            if (_locomocion.DashIniciado)
                _vfxEmbestida.Lanzar(
                    transform.position,
                    _locomocion.State.Velocity,
                    transform.rotation
                );

            _vfxEmbestida.Actualizar(
                _locomocion.DashActivo,
                transform.position,
                _locomocion.State.Velocity
            );
        }

        private void ActualizarSfxEmbestida()
        {
            if (_sfxLocomocion == null || _characterId != CharacterIds.Zendre)
                return;

            if (_locomocion.DashIniciado)
                _sfxLocomocion.EmbestidaInicio();

            _sfxLocomocion.ActualizarEmbestida(_locomocion.DashActivo);
        }

        private void ActualizarVfxSaltoAterrizaje()
        {
            if (_detectorVfxSalto == null)
                return;

            _detectorVfxSalto.Actualizar(
                _locomocion.State.IsGrounded,
                _locomocion.SaltoEnCurso,
                _locomocion.SaltoAereo,
                _locomocion.State.Velocity.y
            );

            if (_detectorVfxSalto.SaltoDesdeSuelo)
                LanzarVfxEnPies(_vfxSalto);

            if (_detectorVfxSalto.Aterrizaje)
                LanzarVfxAterrizaje();
        }

        private void ReproducirSfxSaltoAterrizaje()
        {
            if (_sfxLocomocion == null || _detectorVfxSalto == null)
                return;

            if (_detectorVfxSalto.SaltoDesdeSuelo)
                _sfxLocomocion.Salto();

            if (_detectorVfxSalto.Aterrizaje)
                _sfxLocomocion.Aterrizaje();
        }

        private void LanzarVfxAterrizaje()
        {
            if (_vfxRed == null || _vfxAterrizaje == null)
                return;

            _vfxRed.Lanzar(_vfxAterrizaje, BaseDelControlador(), transform.rotation);
        }

        private Vector3 BaseDelControlador()
        {
            CharacterController controlador = _motor != null ? _motor.Controller : null;
            if (controlador == null)
                return transform.position;

            Vector3 pies = transform.position;
            pies.y = controlador.bounds.min.y + _separacionVfxDelSuelo;
            return pies;
        }

        private void LanzarVfxEnPies(VfxBase efecto)
        {
            if (_vfxRed == null || efecto == null)
                return;

            if (!BuscarSueloBajoLosPies(out RaycastHit impacto))
            {
                _vfxRed.Lanzar(efecto, transform.position, transform.rotation);
                return;
            }

            Vector3 posicion = impacto.point + impacto.normal * _separacionVfxDelSuelo;
            Quaternion rotacion =
                Quaternion.FromToRotation(Vector3.up, impacto.normal) * transform.rotation;
            _vfxRed.Lanzar(efecto, posicion, rotacion);
        }

        private bool BuscarSueloBajoLosPies(out RaycastHit impacto)
        {
            Vector3 origen = transform.position + Vector3.up * _alturaRayoVfxSuelo;
            int cantidad = Physics.RaycastNonAlloc(
                origen,
                Vector3.down,
                _impactosSueloVfx,
                _alturaRayoVfxSuelo + _distanciaVfxAlSuelo,
                Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore
            );

            impacto = default;
            bool encontrado = false;
            for (int i = 0; i < cantidad; i++)
            {
                RaycastHit candidato = _impactosSueloVfx[i];
                if (candidato.collider.transform.IsChildOf(transform))
                    continue;
                if (encontrado && candidato.distance >= impacto.distance)
                    continue;

                impacto = candidato;
                encontrado = true;
            }

            return encontrado;
        }

        private void LanzarVfxDobleSalto()
        {
            if (_vfxRed == null || _vfxDobleSalto == null)
                return;

            Transform origen = _origenVfxDobleSalto != null ? _origenVfxDobleSalto : transform;
            _vfxRed.Lanzar(_vfxDobleSalto, origen.position, transform.rotation);
        }

        private void AplicarMiradaACamara()
        {
            if (_camera != null)
                _camera.ApplyLook(_look.Yaw, _look.Pitch);
        }

        private void ActualizarMirada(InputSnapshot input, float dt)
        {
            bool ganchoActivo = _locomocion != null && _locomocion.GanchoActivo;
            if (ganchoActivo)
            {
                // La fijacion automatica puede arrastrar la camara mientras Ayla es jalada.
                // Durante el gancho se conserva solo el control horizontal y el pitch vuelve
                // gradualmente al horizonte para no dejar la vista apuntando al cielo.
                _fijacion.Liberar();
                ActualizarYawObjetivoGancho();
                _look.Tick(new Vector2(input.Look.x, 0f), dt, MultiplicadorSensibilidadGancho);
                _look.EstablecerOrientacion(
                    _hayYawObjetivoGancho
                        ? Mathf.SmoothDampAngle(
                            _look.Yaw,
                            _yawObjetivoGancho,
                            ref _velocidadYawGancho,
                            0.08f,
                            1080f,
                            dt
                        )
                        : _look.Yaw,
                    Mathf.MoveTowards(_look.Pitch, 0f, 180f * dt)
                );
                return;
            }

            _hayYawObjetivoGancho = false;

            if (_ganchoActivoPrevio || Time.time < _mantenerOrientacionGanchoHasta)
            {
                _look.EstablecerOrientacion(
                    _look.Yaw,
                    Mathf.MoveTowards(_look.Pitch, 0f, 180f * dt)
                );
                return;
            }

            ActualizarFijacion(input.LockOnPressed, input.Look, dt);

            if (_fijacion.Activo)
            {
                _look.EstablecerOrientacion(_fijacion.Yaw, _fijacion.Pitch);
                return;
            }

            _look.Tick(input.Look, dt);
        }

        private LookResolver CrearLookResolver(float yawInicial)
        {
            var config = _camera.Config;
            if (IsOwner)
            {
                Vector2 sensibilidad = new CameraSettingsService(config).Cargar();
                return LookResolver.CrearConSensibilidades(
                    sensibilidad.x,
                    sensibilidad.y,
                    config.PitchMin,
                    config.PitchMax,
                    yawInicial
                );
            }

            return new LookResolver(_sensitivity, config.PitchMin, config.PitchMax, yawInicial);
        }

        private void OnSensibilidadCambiada(float sensibilidadX, float sensibilidadY)
        {
            _look?.EstablecerSensibilidad(sensibilidadX, sensibilidadY);
        }

        private void ActualizarFijacion(bool alternar, Vector2 stick, float dt)
        {
            _candidatosFijacion.Clear();
            foreach (var objetivo in LockOnTarget.Activos)
                _candidatosFijacion.Add(new LockOnCandidate(objetivo.Id, objetivo.PuntoDeMira));

            if (
                _fijacion.Activo
                && _cambioDeFijacion.TryCambiar(
                    stick,
                    _camera.transform.position,
                    _fijacion.PuntoObjetivo,
                    _fijacion.ObjetivoId,
                    _candidatosFijacion,
                    out LockOnCandidate siguiente
                )
            )
                _fijacion.FijarA(siguiente);

            _fijacion.Tick(
                alternar,
                _camera.transform.position,
                _camera.CamaraTransform.forward,
                _look.Yaw,
                _look.Pitch,
                _candidatosFijacion,
                dt
            );
        }

        private static LockOnSettings CrearAjustesFijacion(ThirdPersonCameraConfig config)
        {
            return new LockOnSettings(
                config.LockOnRange,
                config.LockOnSmoothTime,
                config.LockOnPitchMin,
                config.LockOnPitchMax
            );
        }

        private static LockOnSwitchSettings CrearAjustesCambioDeFijacion(
            ThirdPersonCameraConfig config
        )
        {
            return new LockOnSwitchSettings(
                config.LockOnRange,
                config.LockOnSwitchThreshold,
                config.LockOnSwitchResetThreshold,
                config.LockOnSwitchMaxAngle
            );
        }

        private void AlinearConCamaraAlAtacar(InputSnapshot input, bool apuntando)
        {
            bool iniciaAtaque = input.AttackPressed || input.FirePressed;
            if (!_definition.Movement.SnapToCameraOnAttack || apuntando || !iniciaAtaque)
                return;

            float yawObjetivo = _fijacion.Activo
                ? _fijacion.YawHacia(transform.position)
                : _look.Yaw;
            _facing.AlinearCon(yawObjetivo);
            transform.rotation = _facing.Rotacion;
        }

        private void RegistrarDesplazamientoLateralEnCamara(Vector2 movimiento)
        {
            if (_camera == null || !_locomocion.DashIniciado)
                return;

            _camera.RegistrarDesplazamientoLateral(movimiento);
        }

        private void IntentarGanchoApuntado()
        {
            var apuntado = ResolverApuntado(transform.position, out Collider impactado);
            if (!apuntado.HasHit || impactado.GetComponentInParent<PlayerRoot>() != null)
                return;
            bool haciaJefe = impactado.GetComponentInParent<BossController>() != null;
            if (_locomocion.IntentarGancho(transform.position, apuntado.TargetPoint, haciaJefe))
            {
                ActualizarYawObjetivoGancho();
                _velocidadYawGancho = 0f;
                _fijacion.Liberar();
                _camera.PunchFov(8f, 0.2f);
                _feedback?.RegistrarAccionCamara(0.2f);
                LanzarVfxGancho();
                if (_sfxLocomocion != null)
                    _sfxLocomocion.Gancho();
            }
        }

        private void LanzarVfxGancho()
        {
            if (_vfxRed == null || _vfxGancho == null)
                return;

            Transform origen = _origenVfxGancho != null ? _origenVfxGancho : transform;
            _vfxRed.LanzarEntre(_vfxGancho, origen.position, _locomocion.PuntoGancho);
        }

        private void DetenerVfxGancho()
        {
            if (_vfxRed == null || _vfxGancho == null)
                return;

            _vfxRed.Detener(_vfxGancho);
        }

        private void ActualizarYawObjetivoGancho()
        {
            if (_locomocion == null || !_locomocion.GanchoActivo)
                return;

            Vector3 haciaGancho = _locomocion.PuntoGancho - transform.position;
            haciaGancho.y = 0f;
            if (haciaGancho.sqrMagnitude <= 0.001f)
                return;

            _yawObjetivoGancho = Mathf.Atan2(haciaGancho.x, haciaGancho.z) * Mathf.Rad2Deg;
            _hayYawObjetivoGancho = true;
        }

        private void Update()
        {
            if (
                PauseManager.PausadoGlobal
                || (PauseManager.ResultadoGlobal != ResultadoPartida.EnCurso)
            )
                return;

            float dt = Time.deltaTime;

            if (IsServer && _energyPool != null)
            {
                _energyPool.Tick(
                    dt,
                    isDowned: EstadoVida.Value == PlayerLifeState.Abatido,
                    allowRegeneration: NetworkManager.ServerTime.Time
                        >= FinEsperaEnergiaAlRevivir.Value
                );
                Energia.Value = _energyPool.Current;
                if (BarreraActiva.Value && BarreraPerfil != null)
                    ConsumirEnergiaParcialEnServidor(BarreraPerfil.ConsumoEnergiaPorSegundo * dt);
                if (BarreraBloqueada.Value && _energyPool.Current >= _energyPool.Max)
                    BarreraBloqueada.Value = false;
                if (_energyPool.Current <= 0f)
                {
                    BarreraBloqueada.Value = true;
                    BarreraActiva.Value = false;
                }
            }
            if (IsServer && _healthPool != null)
            {
                if (EstadoVida.Value == PlayerLifeState.Abatido)
                    ActualizarEstadoAbatidoEnServidor(dt);
            }

            if (!IsOwner || !_initialSpawnApplied)
                return;

            if (_arenaEncounter == null)
                _arenaEncounter = BuscarEncuentroArena();
            if (_arenaEncounter != null && _arenaEncounter.ArenaSellada.Value)
                LimpiarCheckpointTutorial();

            if (BloqueoAnimacionMovimiento)
                _locomocion.CancelarDashEnCurso();

            var input = _inputReader.Read();
            if (
                input.BarrierHeld
                && _characterId == CharacterIds.Zendre
                && (Energia.Value <= 0f || BarreraBloqueada.Value)
            )
                NotificarFaltaEnergia();
            bool barreraPermitida =
                _characterId == CharacterIds.Zendre
                && BarreraPerfil != null
                && input.BarrierHeld
                && !AtaqueActivo
                && !_locomocion.ClimbActivo
                && !_locomocion.DashActivo
                && !_locomocion.GanchoActivo
                && !(_anchorLauncher != null && _anchorLauncher.AnclaActiva)
                && Energia.Value > 0f
                && !BarreraBloqueada.Value
                && !EstaAbatidoOMuerto;
            if (barreraPermitida != _barreraSolicitada)
            {
                _barreraSolicitada = barreraPermitida;
                if (IsServer)
                    EstablecerBarreraEnServidor(barreraPermitida);
                else
                    SolicitarBarreraRpc(barreraPermitida);
            }
            if (_barreraSolicitada)
            {
                input.JumpPressed = false;
                input.JumpHeld = false;
                input.DashPressed = false;
                input.SprintPressed = false;
                input.AttackPressed = false;
                input.AttackHeld = false;
                input.AttackReleased = false;
                input.FirePressed = false;
                input.FireHeld = false;
                input.FireReleased = false;
                input.GrapplePressed = false;
                input.GrappleHeld = false;
            }
            bool apuntando =
                input.AimHeld && PuedeApuntar && !EstaAbatidoOMuerto && !_locomocion.ClimbActivo;
            ActualizarMirada(input, dt);
            _zendreLocomotionAnimator?.ActualizarApuntado(apuntando, _fijacion.Activo, input.Move);
            if (_aylaAnimator != null)
                _aylaAnimator.SetAimState(_fijacion != null && _fijacion.Activo);

            if (_camera != null)
            {
                _camera.SetBarreraActiva(
                    _barreraSolicitada || BarreraActiva.Value,
                    BarreraPerfil != null ? BarreraPerfil.CameraDistanceOffset : 0f
                );
                _camera.SetCapturaMinionActiva(
                    _anchorLauncher != null && _anchorLauncher.MinionCapturado,
                    _anchorLauncher != null && _anchorLauncher.Perfil != null
                        ? _anchorLauncher.Perfil.AlejamientoCamaraCapturaMinion
                        : 0f
                );
                _camera.ActualizarEncuadre(
                    apuntando && !(_anchorLauncher != null && _anchorLauncher.MinionCapturado),
                    !(_anchorLauncher != null && _anchorLauncher.MinionCapturado)
                        && (AtaqueActivo || _fijacion.Activo)
                        && !EstaAbatidoOMuerto,
                    !(_anchorLauncher != null && _anchorLauncher.MinionCapturado)
                        && _locomocion.Corriendo
                        && !EstaAbatidoOMuerto,
                    dt
                );
            }

            _motor.ProbeGround(_locomocion.State);
            CapturarContextoVfxDash(dt);

            // Sin energia suficiente no arranca el dash ni el doble salto.
            _locomocion.PermitirDash = EnergiaAlcanza(CostoDash);
            _locomocion.PermitirSaltoAereo =
                EnergiaAlcanza(CostoSaltoAereo)
                && (_selloSalto == null || _selloSalto.PermiteSaltoAereo);
            if (input.DashPressed && CostoDash > 0f && !EnergiaAlcanza(CostoDash))
                NotificarFaltaEnergia();
            if (
                input.JumpPressed
                && CostoSaltoAereo > 0f
                && !_locomocion.State.IsGrounded
                && !EnergiaAlcanza(CostoSaltoAereo)
            )
                NotificarFaltaEnergia();

            if (!EstaAbatidoOMuerto)
            {
                if (!_locomocion.ClimbActivo && !BloqueoAnimacionMovimiento)
                {
                    AlinearConCamaraAlAtacar(input, apuntando);
                    IntentarEscaladaEnBorde(input);
                }

                if (!_locomocion.ClimbActivo && !BloqueoAnimacionMovimiento)
                {
                    if (
                        _combat != null
                        && input.DashPressed
                        && _combat.PuedeCancelarConDash
                        && _locomocion.DashDisponible
                        && !(_anchorLauncher != null && _anchorLauncher.AnclaActiva)
                    )
                        _combat.CancelarMeleePorDash();

                    if (
                        _combat != null
                        && input.JumpPressed
                        && _combat.PuedeCancelarConDash
                        && _locomocion.SaltoDisponible
                        && !(_anchorLauncher != null && _anchorLauncher.AnclaActiva)
                    )
                        _combat.CancelarMeleePorSalto();
                }

                if (_combat != null)
                    _combat.Tick(
                        _locomocion.ClimbActivo ? _inputSinControlDuranteEscalada : input,
                        dt
                    );

                if (
                    !_locomocion.ClimbActivo
                    && input.AimHeld
                    && input.GrapplePressed
                    && !(_anchorLauncher != null && _anchorLauncher.MinionCapturado)
                    && !AtaqueActivo
                    && _definition != null
                    && _definition.Grapple != null
                    && _camera != null
                )
                    IntentarGanchoApuntado();
            }

            bool estabaEnDash = _locomocion.DashActivo;
            var intent =
                EstaAbatidoOMuerto || BloqueoAnimacionMovimiento
                    ? _locomocion.TickIncapacitado(dt)
                    : _locomocion.Tick(
                        input,
                        _look.YawRotation,
                        dt,
                        MovimientoBloqueado || BloqueoPorAtaqueAereo,
                        transform.position,
                        ModoPistola,
                        _barreraSolicitada && BarreraPerfil != null
                            ? Mathf.Clamp01(BarreraPerfil.MoveSpeedMultiplier)
                            : MultiplicadorVelocidadLocomocion,
                        _combat != null && _combat.GravedadReducidaPorAtaque
                    );
            bool ganchoActivoActual = _locomocion.GanchoActivo;
            if (_characterId == CharacterIds.Zendre)
                _zendreLocomotionAnimator?.ActualizarGancho(
                    _anchorLauncher != null && _anchorLauncher.AnclaActiva
                );
            if (_ganchoActivoPrevio && !ganchoActivoActual)
            {
                _mantenerOrientacionGanchoHasta = Time.time + 0.55f;
                DetenerVfxGancho();
            }
            if (_aylaAnimator != null)
            {
                _aylaAnimator.SetClimbingState(_locomocion.ClimbActivo);
                _aylaAnimator.SetSprintState(_locomocion.Corriendo);
                _aylaAnimator.SetGanchoState(_locomocion.GanchoActivo && !AtaqueActivo);
                _aylaAnimator.SetDashState(_locomocion.DashActivo);
            }
            _feedback?.ActualizarZoomDash(
                _locomocion.DashActivo,
                _characterId == CharacterIds.Zendre
            );
            if (_characterId == CharacterIds.Zendre)
                _zendreLocomotionAnimator?.ActualizarSalto(
                    _locomocion.SaltoEnCurso,
                    _locomocion.CayendoEnSalto
                );
            var plataformaAnclada =
                _anchorLauncher != null
                && _anchorLauncher.AnclaActiva
                && _anchorLauncher.AnclaActual != null
                && _anchorLauncher.AnclaActual.Pegada.Value
                    ? _anchorLauncher.AnclaActual.PlataformaAnclada
                    : null;
            if (
                _anchorLauncher != null
                && _anchorLauncher.AnclaActiva
                && _anchorLauncher.AnclaActual != null
                && _anchorLauncher.AnclaActual.Pegada.Value
            )
            {
                intent = new MotionIntent(Vector3.zero, ignoreGravity: true);
            }
            if (_anchorLauncher != null && _anchorLauncher.MinionCapturado)
            {
                float factorMovimiento =
                    _anchorLauncher.Perfil != null
                        ? Mathf.Clamp01(_anchorLauncher.Perfil.MovimientoDuranteGiro)
                        : 0f;
                intent = new MotionIntent(
                    new Vector3(
                        intent.Velocity.x * factorMovimiento,
                        intent.Velocity.y,
                        intent.Velocity.z * factorMovimiento
                    ),
                    intent.IgnoreGravity,
                    intent.IgnoreCollision
                );
            }
            bool bloquearTodoMovimiento = BloqueoAnimacionMovimiento;
            if (bloquearTodoMovimiento)
            {
                _locomocion.CancelarDashEnCurso();
                // El bloqueo de estas animaciones debe impedir el desplazamiento horizontal,
                // pero la velocidad vertical sigue necesitando llegar al CharacterController
                // para que la gravedad haga caer al personaje si está en el aire.
                _motor.Apply(
                    new MotionIntent(
                        new Vector3(0f, intent.Velocity.y, 0f),
                        intent.IgnoreGravity,
                        intent.IgnoreCollision
                    ),
                    dt,
                    plataformaAnclada
                );
            }
            else
            {
                Vector3 posicionAntesDeMover = transform.position;
                _motor.Apply(intent, dt, plataformaAnclada);
                ReportarEmbestida(posicionAntesDeMover, dt, estabaEnDash);
            }
            if (_sfxLocomocion != null)
            {
                Vector3 velocidadHorizontal = _locomocion.State.Velocity;
                velocidadHorizontal.y = 0f;
                bool puedeReproducirParada =
                    !_locomocion.DashActivo && !_locomocion.ClimbActivo && !bloquearTodoMovimiento;
                _sfxLocomocion.ActualizarPasos(
                    _locomocion.State.IsGrounded,
                    _locomocion.Corriendo,
                    velocidadHorizontal.magnitude,
                    puedeReproducirParada
                );
            }
            bool alineandoConGancho =
                ganchoActivoActual || Time.time < _mantenerOrientacionGanchoHasta;
            if (
                !bloquearTodoMovimiento
                && _anchorLauncher != null
                && _anchorLauncher.MinionCapturado
            )
            {
                float giro = _anchorLauncher.AvanzarGiroMinion(dt);
                _facing.AlinearCon(_facing.YawActual + giro);
                transform.rotation = _facing.Rotacion;
            }
            else if (!bloquearTodoMovimiento)
            {
                _facing.Tick(
                    _locomocion.State.Velocity,
                    _look.Yaw,
                    apuntando
                        || ModoPistola
                        || alineandoConGancho
                        || (_combat != null && _combat.MovimientoLimitado),
                    dt,
                    alineandoConGancho ? 0.5f : 1f
                );
                transform.rotation = _facing.Rotacion;
            }
            AplicarMiradaACamara();

            DispararFeedbackDeLocomocion();
            if (_locomocion.DashIniciado)
                PedirConsumoDeEnergia(CostoDash);
            if (_locomocion.SaltoAereo)
                PedirConsumoDeEnergia(CostoSaltoAereo);
            ActualizarVfxSaltoAterrizaje();
            ReproducirSfxSaltoAterrizaje();
            if (
                _locomocion.SaltoAereo
                && _characterId == CharacterIds.Ayla
                && _aylaAnimator != null
            )
                _aylaAnimator.IniciarDobleSalto();
            if (_locomocion.SaltoAereo && _characterId == CharacterIds.Ayla)
                LanzarVfxDobleSalto();
            if (_locomocion.SaltoAereo && _sfxLocomocion != null)
                _sfxLocomocion.DobleSalto();
            if (_locomocion.DashIniciado)
            {
                if (_characterId == CharacterIds.Zendre)
                    _zendreLocomotionAnimator?.IniciarAssault();
                DashEmbestidaIniciada?.Invoke();
                LanzarVfxDash();
                if (_sfxLocomocion != null)
                    _sfxLocomocion.Dash(_enSueloAntesDelDash);
            }
            ActualizarVfxEmbestida();
            ActualizarSfxEmbestida();
            RegistrarDesplazamientoLateralEnCamara(input.Move);

            if (ganchoActivoActual != _ganchoActivoPrevio)
            {
                _ganchoActivoPrevio = ganchoActivoActual;
                if (_grappleVisual != null)
                {
                    if (ganchoActivoActual)
                        _grappleVisual.Mostrar(_locomocion.PuntoGancho);
                    else
                        _grappleVisual.Ocultar();
                }
            }
        }

        private void LateUpdate()
        {
            if (!IsOwner || !_initialSpawnApplied)
                return;

            if (transform.position.y > _alturaMaxima)
            {
                if (!_respawnPorAlturaSolicitado)
                {
                    var killPlane = FindAnyObjectByType<KillPlane>();
                    if (killPlane != null)
                        _respawnPorAlturaSolicitado = killPlane.RespawnJugador(this);
                }

                return;
            }

            _respawnPorAlturaSolicitado = false;

            Vector3 currentPosition = transform.position;
            Vector2 currentPlanarPosition = new Vector2(currentPosition.x, currentPosition.z);
            Vector2 initialPlanarPosition = new Vector2(
                _initialSpawnPosition.x,
                _initialSpawnPosition.z
            );
            if (
                !_originResetLogged
                && currentPlanarPosition.sqrMagnitude < 9f
                && initialPlanarPosition.sqrMagnitude > 100f
            )
            {
                _originResetLogged = true;
                Debug.LogError(
                    $"[SPAWN][ORIGIN-RESET] client={NetworkManager.LocalClientId} "
                        + $"owner={OwnerClientId} previous={_lastObservedPosition} "
                        + $"current={currentPosition} frame={Time.frameCount}"
                );
            }

            _lastObservedPosition = currentPosition;
        }

        public void RecibirDanio(float cantidad, bool esInstaKill = false)
        {
            if (!IsServer || _healthPool == null)
                return;

            if (esInstaKill)
            {
                _healthPool.TakeDamage(
                    _healthPool.Current > 0f ? _healthPool.Current : _healthPool.Max
                );
            }
            else
            {
                _healthPool.TakeDamage(cantidad);
            }

            SincronizarVidaEnRed();
            VerificarGameOverEnServidor();
        }

        public void ActivarVulnerabilidadCapturaMinion(float duracion)
        {
            if (!IsServer)
                return;
            _vulnerablePorCapturaHasta = Time.time + Mathf.Max(0f, duracion);
        }

        private bool VulnerablePorCapturaMinion =>
            IsServer && Time.time < _vulnerablePorCapturaHasta;

        [Rpc(SendTo.Server)]
        private void SolicitarBarreraRpc(bool activa) => EstablecerBarreraEnServidor(activa);

        private void EstablecerBarreraEnServidor(bool activa)
        {
            if (!IsServer || _characterId != CharacterIds.Zendre || BarreraPerfil == null)
                return;
            bool activar =
                activa
                && !BarreraBloqueada.Value
                && Energia.Value > 0f
                && EstadoVida.Value == PlayerLifeState.Vivo;
            if (activar && !BarreraActiva.Value)
                _barreraGolpeadaDesdeActivacion = false;
            BarreraActiva.Value = activar;
        }

        private float FraccionEnergia =>
            EnergiaMaxima > 0f ? Mathf.Clamp01(Energia.Value / EnergiaMaxima) : 1f;

        private void AlCambiarBarrera(bool anterior, bool actual)
        {
            _barreraVisual?.Mostrar(actual);
            if (actual && IsOwner && BarreraPerfil != null)
                _camera?.Impacto(BarreraPerfil.ImpulsoCamaraActivacion);
        }

        private void ProcesarGolpeEnBarreraEnServidor(Vector3 origen, float fraccionAntes)
        {
            float fraccionTras = FraccionEnergiaServidor;
            bool romper =
                BarreraActiva.Value
                && TDOM.Gameplay.Combat.BarreraAnimada.DebeRomperse(
                    fraccionTras,
                    fraccionAntes,
                    _barreraGolpeadaDesdeActivacion,
                    BarreraPerfil.UmbralParpadeo
                );
            _barreraGolpeadaDesdeActivacion = true;
            if (romper)
            {
                BarreraActiva.Value = false;
                RomperBarreraRpc();
                return;
            }
            GolpeEnBarreraRpc(origen, fraccionTras);
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void GolpeEnBarreraRpc(Vector3 origen, float fraccionEnergia) =>
            _barreraVisual?.RegistrarGolpe(origen, fraccionEnergia);

        [Rpc(SendTo.ClientsAndHost)]
        private void RomperBarreraRpc() => _barreraVisual?.Romper();

        private float FraccionEnergiaServidor =>
            _energyPool != null && _energyPool.Max > 0f
                ? Mathf.Clamp01(_energyPool.Current / _energyPool.Max)
                : 1f;

        public float DistanciaParadaMinionPorBarrera(Vector3 posicionMinion)
        {
            if (!IsServer || !BarreraActiva.Value || BarreraPerfil == null)
                return 0f;

            Vector3 haciaMinion = posicionMinion - transform.position;
            haciaMinion.y = 0f;
            Vector3 frente = transform.forward;
            frente.y = 0f;
            if (
                haciaMinion.sqrMagnitude < 0.0001f
                || frente.sqrMagnitude < 0.0001f
                || Vector3.Angle(frente, haciaMinion) > BarreraPerfil.FrontArcDegrees * 0.5f
            )
                return 0f;

            return BarreraPerfil.VisualForwardOffset
                + BarreraPerfil.VisualCurveDepth
                + BarreraPerfil.MinionStandOffDistance;
        }

        private PlayerRoot BuscarBarreraProtectora(Vector3 origen)
        {
            if (!IsServer || NetworkManager == null || NetworkManager.SpawnManager == null)
                return null;
            foreach (NetworkObject obj in NetworkManager.SpawnManager.SpawnedObjectsList)
            {
                if (
                    obj == null
                    || !obj.TryGetComponent(out PlayerRoot protector)
                    || protector.CharacterId != CharacterIds.Zendre
                    || !protector.BarreraActiva.Value
                    || protector.BarreraPerfil == null
                )
                    continue;
                Vector3 haciaAtaque = origen - protector.transform.position;
                haciaAtaque.y = 0f;
                Vector3 frente = protector.transform.forward;
                frente.y = 0f;
                if (
                    haciaAtaque.sqrMagnitude < 0.0001f
                    || frente.sqrMagnitude < 0.0001f
                    || Vector3.Angle(frente, haciaAtaque)
                        > protector.BarreraPerfil.FrontArcDegrees * 0.5f
                )
                    continue;
                if (protector == this)
                    return protector;
                Vector3 haciaAliado = transform.position - protector.transform.position;
                haciaAliado.y = 0f;
                float profundidad = Vector3.Dot(haciaAliado, frente.normalized);
                float lateral = (haciaAliado - frente.normalized * profundidad).magnitude;
                if (
                    haciaAliado.magnitude <= protector.BarreraPerfil.AllyProtectionDepth
                    && profundidad <= 0.75f
                    && lateral <= protector.BarreraPerfil.AllyProtectionHalfWidth
                )
                    return protector;
            }
            return null;
        }

        private bool MitigarDanioJefe(
            float cantidad,
            Vector3 origen,
            TipoImpactoBarreraJefe tipo,
            out float danioRestante
        )
        {
            danioRestante = cantidad;
            if (VulnerablePorCapturaMinion)
                return false;
            PlayerRoot protector = BuscarBarreraProtectora(origen);
            if (protector == null)
                return false;
            float danioRestanteConfigurado = tipo switch
            {
                TipoImpactoBarreraJefe.Mano => protector.BarreraPerfil.HandDamageWhileShielding,
                TipoImpactoBarreraJefe.Tentaculo => protector
                    .BarreraPerfil
                    .TentacleDamageWhileShielding,
                TipoImpactoBarreraJefe.Rayo => protector.BarreraPerfil.BeamDamageWhileShielding,
                TipoImpactoBarreraJefe.Mortero => protector
                    .BarreraPerfil
                    .MortarDamageWhileShielding,
                _ => cantidad * (1f - Mathf.Clamp01(protector.BarreraPerfil.BossDamageReduction)),
            };
            danioRestante = Mathf.Clamp(danioRestanteConfigurado, 0f, Mathf.Max(0f, cantidad));
            if (danioRestante >= cantidad)
                return false;
            float fraccionAntes = protector.FraccionEnergiaServidor;
            float interceptado = Mathf.Max(0f, cantidad - danioRestante);
            if (tipo == TipoImpactoBarreraJefe.Mano)
                protector.ConsumirPorcentajeBarreraEnServidor(
                    protector.BarreraPerfil.HandStaminaCostPercent
                );
            else if (tipo == TipoImpactoBarreraJefe.Tentaculo)
                protector.ConsumirPorcentajeBarreraEnServidor(
                    protector.BarreraPerfil.TentacleStaminaCostPercent
                );
            else
                protector.ConsumirCostoBarreraEnServidor(
                    interceptado
                        * Mathf.Max(0f, protector.BarreraPerfil.BossEnergyPerDamageIntercepted)
                );
            protector.ProcesarGolpeEnBarreraEnServidor(origen, fraccionAntes);
            return true;
        }

        public bool MitigarGolpeMinion(float cantidad, Vector3 origen)
        {
            if (VulnerablePorCapturaMinion)
                return false;
            PlayerRoot protector = BuscarBarreraProtectora(origen);
            if (protector == null)
                return false;
            float fraccionAntes = protector.FraccionEnergiaServidor;
            protector.ConsumirPorcentajeBarreraEnServidor(
                protector.BarreraPerfil.MinionStaminaCostPercent
            );
            protector.ProcesarGolpeEnBarreraEnServidor(origen, fraccionAntes);
            return true;
        }

        public void RecibirDanioDelJefe(
            float cantidad,
            Vector3 fuente,
            bool esInstaKill = false,
            TipoImpactoBarreraJefe tipoBarrera = TipoImpactoBarreraJefe.Otro
        )
        {
            if (!IsServer || _healthPool == null)
                return;

            bool barreraMitigo = MitigarDanioJefe(
                cantidad,
                fuente,
                tipoBarrera,
                out float danioRestante
            );
            if (!barreraMitigo)
                RecibirDanio(cantidad, esInstaKill);
            else if (danioRestante > 0f)
                RecibirDanio(danioRestante, esInstaKill: false);

            if (barreraMitigo && danioRestante <= 0f)
                return;
            if (EstaAbatidoOMuerto)
                return;

            // El servidor conserva la referencia autoritativa al NetworkObject del ancla.
            // La RPC siguiente limpia también el estado y los VFX del cliente dueño.
            _anchorLauncher?.CancelarPorGolpe();
            InterrumpirAccionesPorGolpeRpc();
            if (Time.time < _siguienteRetrocesoJefe)
                return;

            _siguienteRetrocesoJefe = Time.time + _inmunidadRetrocesoJefe;
            Vector3 direccion = transform.position - fuente;
            direccion.y = 0f;
            if (direccion.sqrMagnitude < 1e-4f)
            {
                direccion =
                    transform.position - (_jefe != null ? _jefe.transform.position : fuente);
                direccion.y = 0f;
            }
            EmpujarDesdeServidor(
                direccion,
                _distanciaRetrocesoJefe,
                _alturaRetrocesoJefe,
                _duracionRetrocesoJefe
            );
        }

        [Rpc(SendTo.Owner)]
        private void InterrumpirAccionesPorGolpeRpc()
        {
            _combat?.InterrumpirPorGolpe();
            _locomocion?.CancelarDashEnCurso();
            _locomocion?.CancelarGanchoEnCurso();
            _anchorLauncher?.CancelarPorGolpe();
            _motor?.CancelarEmpuje();
            _grappleVisual?.Ocultar();
            _ganchoActivoPrevio = false;
            _mantenerOrientacionGanchoHasta = 0f;
            _hayYawObjetivoGancho = false;
        }

        public void AplicarDanioEnServidor(float cantidad, bool esInstaKill = false) =>
            RecibirDanio(cantidad, esInstaKill);

        /// <summary>
        /// Solo servidor: si el jugador se beneficiaría de ese efecto ahora mismo. Curar: está
        /// vivo y con la vida incompleta. Los tickets de power-ups siguientes agregan casos.
        /// </summary>
        public bool NecesitaPowerUp(TipoEfectoPowerUp efecto)
        {
            if (!IsServer || _healthPool == null)
                return false;

            switch (efecto)
            {
                case TipoEfectoPowerUp.Curar:
                    return _healthPool.State == PlayerLifeState.Vivo
                        && _healthPool.Current < _healthPool.Max;
                default:
                    return false;
            }
        }

        public bool AplicarPowerUp(PowerUpProfile perfil)
        {
            if (perfil == null || !NecesitaPowerUp(perfil.Efecto))
                return false;

            switch (perfil.Efecto)
            {
                case TipoEfectoPowerUp.Curar:
                    _healthPool.Heal(perfil.Magnitud);
                    SincronizarVidaEnRed();
                    break;
                default:
                    return false;
            }

            PowerUpAplicadoRpc();
            return true;
        }

        [Rpc(SendTo.Owner)]
        private void PowerUpAplicadoRpc()
        {
            if (_feedback != null)
                _feedback.OnPowerUpRecibido();
        }

        private void ActualizarEstadoAbatidoEnServidor(float dt)
        {
            PlayerRoot companeroVivo = ObtenerCompaneroVivoCercano(RadioRevivir);
            _healthPool.TickDowned(dt, companeroVivo != null, DuracionRevivir, VidaAlRevivir);
            SincronizarVidaEnRed();

            if (_healthPool.State == PlayerLifeState.Muerto)
                VerificarGameOverEnServidor();
        }

        private void SincronizarVidaEnRed()
        {
            Vida.Value = _healthPool.Current;
            TiempoAbatidoRestante.Value = _healthPool.DownedRemainingTime;
            ProgresoRevivir.Value = _healthPool.ReviveProgress;
            EstadoVida.Value = _healthPool.State;
        }

        private PlayerRoot ObtenerCompaneroVivoCercano(float distanciaMaxima)
        {
            if (NetworkManager == null || NetworkManager.SpawnManager == null)
                return null;

            PlayerRoot companeroCercano = null;
            float menorDistancia = distanciaMaxima;

            foreach (var objeto in NetworkManager.SpawnManager.SpawnedObjectsList)
            {
                if (objeto == null || objeto == NetworkObject)
                    continue;

                if (objeto.TryGetComponent(out PlayerRoot otroJugador))
                {
                    if (
                        otroJugador.IsSpawned
                        && otroJugador.EstadoVida.Value == PlayerLifeState.Vivo
                    )
                    {
                        float d = Vector3.Distance(
                            transform.position,
                            otroJugador.transform.position
                        );
                        if (d <= menorDistancia)
                        {
                            menorDistancia = d;
                            companeroCercano = otroJugador;
                        }
                    }
                }
            }

            return companeroCercano;
        }

        private void VerificarGameOverEnServidor()
        {
            if (!IsServer)
                return;

            if (PauseManager.ResultadoGlobal != ResultadoPartida.EnCurso)
                return;

            if (NetworkManager == null || NetworkManager.SpawnManager == null)
                return;

            _vidasJugadores.Clear();
            foreach (var objeto in NetworkManager.SpawnManager.SpawnedObjectsList)
            {
                if (
                    objeto != null
                    && objeto.IsSpawned
                    && objeto.TryGetComponent(out PlayerRoot jugador)
                    && jugador._healthPool != null
                )
                {
                    _vidasJugadores.Add(jugador._healthPool);
                }
            }

            if (HealthPool.CheckGameOver(_vidasJugadores))
                DispararGameOverEnServidor();
        }

        private void DispararGameOverEnServidor()
        {
            if (!IsServer)
                return;

            int fase = _jefe != null ? _jefe.Fase.Value : 1;

            var sessionManager = ObtenerGameSessionManager();
            if (sessionManager != null)
            {
                sessionManager.FinalizarPartidaPorDerrotaDesdeServidor(fase);
                return;
            }

            foreach (var objeto in NetworkManager.SpawnManager.SpawnedObjectsList)
            {
                if (objeto != null && objeto.TryGetComponent(out PauseManager pauseManager))
                {
                    pauseManager.EstablecerResultadoDesdeServidor(ResultadoPartida.Derrota);
                    return;
                }
            }
        }

        private GameSessionManager ObtenerGameSessionManager()
        {
            if (NetworkManager != null && NetworkManager.SpawnManager != null)
            {
                foreach (var objeto in NetworkManager.SpawnManager.SpawnedObjectsList)
                {
                    if (objeto != null && objeto.TryGetComponent(out GameSessionManager manager))
                        return manager;
                }
            }

            return null;
        }
    }
}
