using System;
using System.Collections;
using System.Collections.Generic;
using TDOM.Contracts;
using TDOM.Data;
using TDOM.Gameplay.Combat;
using TDOM.POCO.ScriptableObjects;
using TDOM.Unity.Player;
using TDOM.Unity.UI;
using Unity.Netcode;
using UnityEngine;

namespace TDOM.Unity.Combat
{
    public class BossController : NetworkBehaviour
    {
        [Header("Fase de Combate")]
        public NetworkVariable<int> Fase = new NetworkVariable<int>(
            1,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        public NetworkVariable<float> Vida = new NetworkVariable<float>(
            1f,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        [Header("Identidad")]
        [SerializeField]
        private BossIdentity _identidad;

        public string Nombre => _identidad != null ? _identidad.Nombre : string.Empty;

        public static event Action<BossController> Spawned;
        public static event Action<BossController> Despawned;

        public static void ObservarJefe(NetworkManager red, Action<BossController> alAparecer)
        {
            Spawned += alAparecer;
            if (TryEncontrarSpawneado(red, out BossController jefe))
                alAparecer(jefe);
        }

        public static void DejarDeObservarJefe(Action<BossController> alAparecer) =>
            Spawned -= alAparecer;

        internal static bool TryEncontrarSpawneado(NetworkManager red, out BossController jefe)
        {
            jefe = null;
            if (red == null || red.SpawnManager == null)
                return false;

            foreach (var objeto in red.SpawnManager.SpawnedObjectsList)
            {
                if (objeto != null && objeto.TryGetComponent(out jefe))
                    return true;
            }

            return false;
        }

        public event Action<int, int> OnFaseChanged;

        /// <summary>Evento autoritativo: la fase cambió por el flujo de daño del servidor.</summary>
        public event Action<int, int> FaseIniciadaEnServidor;

        /// <summary>Tick de movimiento emitido solo por el servidor para BossMovement.</summary>
        public event Action<float, int, bool, BossAttackKind> ServerMovementTick;

        private bool _pausado;

        public void Pausar(bool pausado) => _pausado = pausado;

        public bool Pausado =>
            _pausado
            || PauseManager.PausadoGlobal
            || (PauseManager.ResultadoGlobal != ResultadoPartida.EnCurso);

        private bool EnTransicion => _maquina != null && _maquina.EnTransicion;

        [Header("Puntos Débiles (Ojos)")]
        [SerializeField]
        private HitZone[] _hitZones;

        public HitZone[] HitZones => _hitZones;

        [SerializeField]
        private OjosArek _ojos;

        private bool _ojosListos;

        [Header("Phase System")]
        [SerializeField]
        private BossPhaseProfile[] _fases;

        /// <summary>Perfil de la fase actual (null si no está configurado). Lo usa MinionSpawner.</summary>
        public BossPhaseProfile PerfilFaseActual => PerfilDeFase(Fase.Value);

        public RitmoAtaque RitmoFaseActual => RitmoDe(PerfilFaseActual);

        private static RitmoAtaque RitmoDe(BossPhaseProfile perfil) =>
            perfil != null
                ? new RitmoAtaque(perfil.MultiplicadorFrecuencia, perfil.MultiplicadorVelocidad)
                : RitmoAtaque.Normal;

        /// <summary>
        /// Solo servidor: false mientras hay un ataque en curso (aviso incluido) y durante la
        /// espera posterior. El jefe no rota (fase 1) ni se traslada (fase 2 en adelante).
        /// </summary>
        public bool PuedeMoverse => _ataques == null || _ataques.MovimientoPermitido;

        [SerializeField]
        private float _vidaMaxima = 1000f;

        private BossPhaseStateMachine _maquina;

        [Header("Patrón de ataques")]
        [SerializeField]
        private float _cooldownEntreAtaques = 6.5f;

        [SerializeField]
        private float _duracionTelegraph = 1.25f;

        [SerializeField]
        private AtaquesArek _ataques;
        private BossAttackScheduler _scheduler;

        [SerializeField]
        private ReaccionRushProfile _perfilReaccionRush;
        private RegistroDanioVentana _registroRush;
        private float _cooldownRush;
        private float _tiempoReaccionRush;
        private int _indiceEnFase;

        [Header("Visual por fase")]
        [SerializeField]
        private Renderer[] _renderersCuerpo;

        [SerializeField]
        private ParticleSystem _efectoTransicion;

        [SerializeField]
        private BossTransitionVisual _transicionVisual;

        [SerializeField]
        private BossPhaseVisual[] _transicionesAdicionales = System.Array.Empty<BossPhaseVisual>();

        private BossPhaseVisual TransicionVisualActual => VisualDeFase(Fase.Value);

        private BossPhaseVisual VisualDeFase(int fase)
        {
            foreach (var visual in _transicionesAdicionales)
                if (visual != null && visual.Corresponde(fase))
                    return visual;
            return _transicionVisual;
        }

        private void OcultarTransiciones()
        {
            _transicionVisual?.Ocultar();
            foreach (var visual in _transicionesAdicionales)
                if (visual != null)
                    visual.Ocultar();
        }

        private readonly NetworkVariable<double> _finTransicionVisual =
            new NetworkVariable<double>();
        private readonly NetworkVariable<float> _restanteVisualEnPausa = new NetworkVariable<float>(
            ProgresoTransicionVisual.SinPausa
        );
        private bool _mostrandoTransicionVisual;
        private float _progresoCinematica = ProgresoTransicionVisual.SinPausa;

        private static readonly int IdColorBase = Shader.PropertyToID("_BaseColor");
        private static readonly int IdColorEmision = Shader.PropertyToID("_EmissionColor");
        private const string KeywordEmision = "_EMISSION";

        private Material[] _materialesCuerpo = Array.Empty<Material>();
        private Coroutine _destello;
        private readonly List<PlayerRoot> _jugadores = new List<PlayerRoot>();

        [Header("Debug UI")]
        [SerializeField]
        private bool _mostrarDebugUI = true;

        private void Awake()
        {
            if (_hitZones == null || _hitZones.Length == 0)
            {
                _hitZones = GetComponentsInChildren<HitZone>();
            }

            PrepararMaterialesCuerpo();
        }

        public override void OnNetworkSpawn()
        {
            Fase.OnValueChanged += HandleFaseChanged;
            AplicarColorFase(Fase.Value);
            Spawned?.Invoke(this);

            Debug.Log(
                $"[BossController] Spawneado en red. Fase inicial: {Fase.Value}, IsServer: {IsServer}"
            );

            if (!IsServer)
                return;

            if (_fases == null || _fases.Length == 0)
            {
                Debug.LogError("[BossController] No hay BossPhaseProfile configurados.");
                return;
            }

            _maquina = new BossPhaseStateMachine(_fases);
            _maquina.Muerto += AlMorir;
            _maquina.TransicionTerminada += AlTerminarTransicion;
            _maquina.VidaCambiada += AlCambiarVida;
            Vida.Value = _maquina.VidaActual;

            if (_ojos == null)
                _ojos = GetComponent<OjosArek>();

            _ojosListos = _ojos != null && _ojos.Preparar(_hitZones, _maquina, _fases);
            if (!_ojosListos)
                return;

            _scheduler = new BossAttackScheduler(
                _maquina,
                _cooldownEntreAtaques,
                _duracionTelegraph
            );
            _scheduler.AplicarRitmo(RitmoFaseActual);
            _indiceEnFase = 0;
            _registroRush = new RegistroDanioVentana();

            // TW-96
            if (_ataques == null)
                _ataques = GetComponent<AtaquesArek>();

            if (_hitZones == null)
                return;

            foreach (var hz in _hitZones)
            {
                if (hz == null)
                    continue;

                hz.ZonaDanada += OnDanioZona;
            }
        }

        public override void OnNetworkDespawn()
        {
            OcultarTransiciones();
            _mostrandoTransicionVisual = false;
            _progresoCinematica = ProgresoTransicionVisual.SinPausa;
            Despawned?.Invoke(this);
            Fase.OnValueChanged -= HandleFaseChanged;

            if (_maquina != null)
            {
                _maquina.TransicionTerminada -= AlTerminarTransicion;
                _maquina.Muerto -= AlMorir;
                _maquina.VidaCambiada -= AlCambiarVida;
            }

            if (_hitZones == null)
                return;

            foreach (var hz in _hitZones)
            {
                if (hz == null)
                    continue;

                hz.ZonaDanada -= OnDanioZona;
            }
        }

        private void HandleFaseChanged(int anterior, int actual)
        {
            _progresoCinematica = ProgresoTransicionVisual.SinPausa;
            Debug.Log($"[BossController] Fase cambió de {anterior} a {actual}");
            AplicarColorFase(actual);
            OnFaseChanged?.Invoke(anterior, actual);
        }

        private void OnDanioZona(HitZone zona, float cantidad)
        {
            if (!IsServer)
                return;

            if (cantidad <= 0f)
                return;

            if (!_ojosListos)
                return;

            if (Pausado)
                return;

            // El ojo se queda con su parte del golpe: lo que baja la vida del jefe es lo que el ojo
            // realmente absorbió (un ojo cerrado o con escudo no absorbe nada), no el daño bruto.
            bool cambioDeFase = _ojos.AplicarDanio(zona, cantidad, out float fraccionVida);
            if (fraccionVida <= 0f)
                return;

            float danioAlJefe = fraccionVida * _vidaMaxima;
            Debug.Log(
                $"[BossController] Daño en el ojo {zona.ZoneIndex:D2}: {cantidad:F1} -> {danioAlJefe:F1} a la vida del jefe ({fraccionVida:P2})"
            );

            if (
                _perfilReaccionRush != null
                && _registroRush != null
                && _cooldownRush <= 0f
                && _registroRush.Registrar(
                    danioAlJefe,
                    Time.time,
                    _perfilReaccionRush.ventanaSegundos,
                    _vidaMaxima,
                    _perfilReaccionRush.porcentajeVida
                )
            )
            {
                IniciarReaccionRush();
            }

            if (!cambioDeFase)
                return;

            Debug.Log($"[BossController] Cambio de fase detectado: {_maquina.FaseActual}");
            EntrarAFase(_maquina.FaseActual);
        }

        private void EntrarAFase(int nuevaFase)
        {
            int faseAnterior = Fase.Value;
            CambiarFase(nuevaFase);
            FaseIniciadaEnServidor?.Invoke(faseAnterior, nuevaFase);
            if (TransicionVisualActual != null && TransicionVisualActual.Corresponde(nuevaFase))
            {
                _finTransicionVisual.Value =
                    NetworkManager.ServerTime.Time + _maquina.TiempoTransicionRestante;
                _restanteVisualEnPausa.Value = Pausado
                    ? _maquina.TiempoTransicionRestante
                    : ProgresoTransicionVisual.SinPausa;
            }
            _indiceEnFase = 0;
            RestaurarEnergiaJugadores();
            CambioDeFaseRpc(nuevaFase);

            if (!_maquina.EnTransicion)
                AlTerminarTransicion();
        }

        private void AlCambiarVida(float vida) => Vida.Value = vida;

        private void AlMorir()
        {
            if (!IsServer)
                return;

            if (GameSessionManager.Instance == null)
            {
                Debug.LogError("No se encontró GameSessionManager para registrar la victoria.");
                return;
            }

            GameSessionManager.Instance.FinalizarPartidaDesdeServidor();
        }

        private void AlTerminarTransicion()
        {
            _finTransicionVisual.Value = 0d;
            _scheduler?.ReiniciarPorCambioDeFase();
            _scheduler?.AplicarRitmo(RitmoFaseActual);
            _indiceEnFase = 0;

            // Fase nueva: los ojos vuelven a abrirse todos con la vida llena.
            if (_ojosListos && _maquina != null && !_maquina.EstaMuerto)
                _ojos.ReabrirOjos();
        }

        private void RestaurarEnergiaJugadores()
        {
            if (_ataques == null)
            {
                Debug.LogWarning(
                    "[BossController] Sin AtaquesArek: no se pudo restaurar la energía."
                );
                return;
            }

            _ataques.ListarJugadores(_jugadores);
            foreach (var jugador in _jugadores)
                jugador.RestaurarEnergiaPorCambioDeFase();
        }

        private void Update()
        {
            ActualizarPausaVisual();
            if (!IsServer || _scheduler == null || Pausado)
                return;

            if (_cooldownRush > 0f)
                _cooldownRush = Mathf.Max(0f, _cooldownRush - Time.deltaTime);
            if (_tiempoReaccionRush > 0f)
            {
                _tiempoReaccionRush = Mathf.Max(0f, _tiempoReaccionRush - Time.deltaTime);
                ServerMovementTick?.Invoke(
                    Time.deltaTime,
                    Fase.Value,
                    false,
                    _scheduler.AtaqueActual
                );
                return;
            }

            _maquina.Tick(Time.deltaTime);
            if (_maquina.EstaMuerto)
                return;

            if (Pausado)
                return;

            bool ataqueEnCurso = _ataques != null && _ataques.AtaqueEnCurso;
            var evento = _scheduler.Tick(Time.deltaTime, ataqueEnCurso, out var ataque);
            ServerMovementTick?.Invoke(
                Time.deltaTime,
                Fase.Value,
                _scheduler.EnTelegraph,
                _scheduler.AtaqueActual
            );

            switch (evento)
            {
                case EventoAtaque.Telegraph:
                    TelegraphAtaqueRpc(ataque);
                    if (_ataques != null)
                        _ataques.Lanzar(ataque);
                    break;
                case EventoAtaque.Impacto:
                    ImpactoAtaqueRpc(ataque);
                    _indiceEnFase++;
                    break;
            }
        }

        private void IniciarReaccionRush()
        {
            _tiempoReaccionRush = Mathf.Max(0.1f, _perfilReaccionRush.duracionReaccion);
            _cooldownRush = Mathf.Max(0f, _perfilReaccionRush.cooldown);
            _scheduler.Interrumpir(0f);
            ReaccionRushRpc();

            if (_ataques == null)
                return;
            _ataques.ListarJugadores(_jugadores);
            float radio = Mathf.Max(0f, _perfilReaccionRush.radio);
            foreach (var jugador in _jugadores)
            {
                Vector3 diferencia = jugador.transform.position - transform.position;
                diferencia.y = 0f;
                if (diferencia.magnitude > radio)
                    continue;

                if (_perfilReaccionRush.danio > 0f)
                    jugador.AplicarDanioEnServidor(_perfilReaccionRush.danio);
                if (diferencia.sqrMagnitude < 0.0001f)
                    diferencia = transform.forward;
                jugador.EmpujarDesdeServidor(
                    diferencia,
                    _perfilReaccionRush.distanciaEmpuje,
                    _perfilReaccionRush.alturaEmpuje,
                    _perfilReaccionRush.duracionEmpuje
                );
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void ReaccionRushRpc()
        {
            var animator = GetComponentInChildren<Animator>();
            if (animator == null)
                return;
            string trigger =
                _perfilReaccionRush != null ? _perfilReaccionRush.triggerAnimator : "Mano";
            if (string.IsNullOrWhiteSpace(trigger))
                trigger = "Mano";

            int triggerHash = Animator.StringToHash(trigger);
            foreach (var parametro in animator.parameters)
            {
                if (
                    parametro.nameHash != triggerHash
                    || parametro.type != AnimatorControllerParameterType.Trigger
                )
                    continue;

                animator.SetTrigger(triggerHash);
                return;
            }

            Debug.LogWarning(
                $"[BossController] El Animator del jefe no tiene el trigger '{trigger}'.",
                animator
            );
        }

        [Rpc(SendTo.ClientsAndHost)]
        public void TelegraphAtaqueRpc(BossAttackKind ataque)
        {
            Debug.Log($"[BossController][RPC Telegraph] Aviso de ataque: {ataque}");
        }

        [Rpc(SendTo.ClientsAndHost)]
        public void ImpactoAtaqueRpc(BossAttackKind ataque)
        {
            Debug.Log($"[BossController][RPC Impacto] Golpe: {ataque}");
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void CambioDeFaseRpc(int fase)
        {
            var visual = VisualDeFase(fase);
            if (visual != null && visual.Corresponde(fase))
            {
                if (_destello != null)
                {
                    StopCoroutine(_destello);
                    _destello = null;
                    FijarEmision(Color.black);
                }
                JugadorLocal()?.SacudidaCambioDeFase();
                return;
            }

            if (_efectoTransicion != null)
                _efectoTransicion.Play();

            var perfil = PerfilDeFase(fase);
            if (perfil != null && _materialesCuerpo.Length > 0)
            {
                if (_destello != null)
                    StopCoroutine(_destello);
                _destello = StartCoroutine(Destello(perfil));
            }

            JugadorLocal()?.SacudidaCambioDeFase();
        }

        private void CambiarFase(int nuevaFase)
        {
            if (!IsServer)
                return;

            Debug.Log($"[BossController][SERVER] Cambiando fase a: {nuevaFase}");
            Fase.Value = nuevaFase;
        }

        private void ActualizarPausaVisual()
        {
            if (!IsServer || _finTransicionVisual.Value <= 0d || _maquina == null)
                return;

            if (Pausado && _restanteVisualEnPausa.Value < 0f)
                _restanteVisualEnPausa.Value = _maquina.TiempoTransicionRestante;
            else if (!Pausado && _restanteVisualEnPausa.Value >= 0f)
            {
                _finTransicionVisual.Value =
                    NetworkManager.ServerTime.Time + _restanteVisualEnPausa.Value;
                _restanteVisualEnPausa.Value = ProgresoTransicionVisual.SinPausa;
            }
        }

        private void LateUpdate()
        {
            if (!IsSpawned || TransicionVisualActual == null)
                return;

            OcultarTransiciones();
            TransicionVisualActual.TiempoSincronizado = NetworkManager.ServerTime.Time;
            var perfil = PerfilDeFase(Fase.Value);
            if (
                !TransicionVisualActual.Corresponde(Fase.Value)
                || _progresoCinematica >= 1f
                || (_finTransicionVisual.Value <= 0d && _progresoCinematica < 0f)
                || perfil == null
            )
            {
                TransicionVisualActual.Ocultar();
                if (_mostrandoTransicionVisual)
                    AplicarColorFase(Fase.Value);
                _mostrandoTransicionVisual = false;
                if (Vida.Value > 0f && TransicionVisualActual.Corresponde(Fase.Value))
                    TransicionVisualActual.MostrarPersistente();
                return;
            }

            float progreso =
                _progresoCinematica >= 0f
                    ? _progresoCinematica
                    : ProgresoTransicionVisual.Calcular(
                        _finTransicionVisual.Value,
                        NetworkManager.ServerTime.Time,
                        _restanteVisualEnPausa.Value,
                        perfil.DuracionTransicion
                    );
            var anterior = PerfilDeFase(Fase.Value - 1);
            Color color = Color.Lerp(
                anterior != null ? anterior.ColorFase : perfil.ColorFase,
                perfil.ColorFase,
                TransicionVisualActual.MezclaColor(progreso)
            );
            foreach (var material in _materialesCuerpo)
                material.SetColor(IdColorBase, color);
            TransicionVisualActual.Mostrar(progreso, perfil.DuracionTransicion);
            _mostrandoTransicionVisual = true;
        }

        public void MostrarTransicionCinematica(float progreso) =>
            _progresoCinematica = Mathf.Clamp01(progreso);

        public void TerminarTransicionCinematica()
        {
            _progresoCinematica = 1f;
            OcultarTransiciones();
            AplicarColorFase(Fase.Value);
            if (IsServer && _maquina != null)
                _maquina.Tick(_maquina.TiempoTransicionRestante);
        }

        public void RegistrarDanioEnZona(int index, float cantidad)
        {
            if (!IsServer)
                return;

            if (_hitZones != null && index >= 0 && index < _hitZones.Length)
            {
                _hitZones[index].RegistrarDanio(cantidad);
            }
        }

        private BossPhaseProfile PerfilDeFase(int fase)
        {
            if (_fases == null)
                return null;

            foreach (var perfil in _fases)
            {
                if (perfil != null && perfil.Fase == fase)
                    return perfil;
            }
            return null;
        }

        private void PrepararMaterialesCuerpo()
        {
            if (_renderersCuerpo == null || _renderersCuerpo.Length == 0)
                _renderersCuerpo = BuscarRenderersCuerpo();

            if (_renderersCuerpo.Length == 0)
            {
                Debug.LogWarning(
                    "[BossController] Sin renderers del cuerpo: no habrá color por fase ni destello."
                );
                return;
            }

            var materiales = new List<Material>();
            var sinColorBase = new Dictionary<string, List<string>>();
            foreach (var r in _renderersCuerpo)
            {
                if (r == null)
                    continue;

                var material = r.material;
                if (!material.HasProperty(IdColorBase))
                {
                    string shader = material.shader.name;
                    if (!sinColorBase.TryGetValue(shader, out var partes))
                        sinColorBase[shader] = partes = new List<string>();
                    partes.Add(r.name);
                }
                material.EnableKeyword(KeywordEmision);
                material.SetColor(IdColorEmision, Color.black);
                materiales.Add(material);
            }
            _materialesCuerpo = materiales.ToArray();

            // Un solo aviso por shader (no uno por parte del modelo): esas partes no cambian de
            // color por fase ni con el destello hasta que el shader tenga una propiedad _BaseColor.
            foreach (var par in sinColorBase)
            {
                Debug.LogWarning(
                    $"[BossController] El shader '{par.Key}' no tiene _BaseColor "
                        + $"({par.Value.Count} partes, sin color por fase ni destello): "
                        + string.Join(", ", par.Value)
                );
            }
        }

        private Renderer[] BuscarRenderersCuerpo()
        {
            var encontrados = new List<Renderer>();
            var ojosVisual = GetComponent<OjosArekVisual>();
            foreach (var r in GetComponentsInChildren<Renderer>())
            {
                bool esMalla = r is MeshRenderer || r is SkinnedMeshRenderer;
                bool esOjo = ojosVisual != null && ojosVisual.UsaRenderer(r);
                if (esMalla && r.enabled && !esOjo && r.GetComponent<HitZone>() == null)
                    encontrados.Add(r);
            }
            return encontrados.ToArray();
        }

        private void AplicarColorFase(int fase)
        {
            var perfil = PerfilDeFase(fase);
            if (perfil == null)
                return;

            foreach (var material in _materialesCuerpo)
                material.SetColor(IdColorBase, perfil.ColorFase);
        }

        private IEnumerator Destello(BossPhaseProfile perfil)
        {
            float duracion = perfil.DuracionDestello;
            float transcurrido = 0f;
            while (transcurrido < duracion)
            {
                float fuerza = perfil.IntensidadDestello * (1f - transcurrido / duracion);
                FijarEmision(perfil.ColorDestello * fuerza);
                transcurrido += Time.deltaTime;
                yield return null;
            }

            FijarEmision(Color.black);
            _destello = null;
        }

        private void FijarEmision(Color color)
        {
            foreach (var material in _materialesCuerpo)
                material.SetColor(IdColorEmision, color);
        }

        private PlayerRoot JugadorLocal()
        {
            var cliente = NetworkManager.LocalClient;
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

        private string SiguienteAtaqueParaDebug()
        {
            if (_maquina == null)
                return "-";

            var orden = _fases[_maquina.FaseActual - 1].OrdenDeAtaque;
            if (orden == null || orden.Length == 0)
                return "-";

            int indiceSiguiente = (_indiceEnFase + 1) % orden.Length;
            return orden[indiceSiguiente].Tipo.ToString();
        }

        private void OnGUI()
        {
            if (!Application.isEditor || !_mostrarDebugUI || !IsSpawned)
                return;

            GUILayout.BeginArea(new Rect(10, 200, 490, 480), "Boss AREK Debug", GUI.skin.window);

            string rol = IsServer
                ? (IsHost ? "Host (Server + Client)" : "Dedicated Server")
                : "Client";
            GUILayout.Label($"Rol: {rol}");
            GUILayout.Label($"Fase Actual (NetworkVariable): {Fase.Value}");

            if (IsServer && _scheduler != null)
            {
                if (EnTransicion)
                {
                    GUILayout.Label($"En transición ({_maquina.TiempoTransicionRestante:F1}s)");
                }
                else
                {
                    string etapa = _scheduler.EnTelegraph ? "Telegraph" : "Cooldown";
                    GUILayout.Label($"Ataque actual: {_scheduler.AtaqueActual} ({etapa})");
                    GUILayout.Label($"Siguiente: {SiguienteAtaqueParaDebug()}");
                    GUILayout.Label($"Tiempo restante: {_scheduler.TiempoRestante:F2} s");
                }
            }
            else
            {
                GUILayout.Label("Patrón de ataques: solo visible en el servidor");
            }

            GUILayout.Space(6);
            GUILayout.Label($"Puntos Débiles (HitZones: {_hitZones?.Length ?? 0}):");

            if (_hitZones != null)
            {
                for (int i = 0; i < _hitZones.Length; i++)
                {
                    var hz = _hitZones[i];
                    if (hz == null)
                        continue;

                    GUILayout.BeginHorizontal();
                    string estado =
                        _ojos != null && i < _ojos.TotalOjos ? _ojos.Estado(i).ToString() : "-";
                    GUILayout.Label(
                        $"[{hz.ZoneIndex:D2}] {estado}: {hz.DanioAcumulado.Value:F0} dmg",
                        GUILayout.Width(180)
                    );

                    if (IsServer)
                    {
                        if (GUILayout.Button("Abrir", GUILayout.Width(55)))
                            _ojos?.AbrirOjoParaDebug(i);

                        if (GUILayout.Button("+10", GUILayout.Width(50)))
                        {
                            hz.RegistrarDanio(10f);
                        }

                        if (GUILayout.Button("Matar", GUILayout.Width(55)))
                        {
                            OnDanioZona(hz, float.MaxValue);
                        }

                        if (GUILayout.Button("Golpe", GUILayout.Width(60)))
                        {
                            hz.RegistrarImpacto(
                                10f,
                                NetworkManager.LocalClientId,
                                TipoImpactoOjo.Melee
                            );
                        }
                    }
                    GUILayout.EndHorizontal();
                }
            }

            GUILayout.EndArea();
        }
    }
}
