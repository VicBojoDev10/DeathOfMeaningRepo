using System.Collections.Generic;
using TDOM.Contracts;
using UnityEngine;

namespace TDOM.Unity.Combat
{
    /// <summary>
    /// El modelo base reproduce Idle, Mano y Mortero. El FBX 0016 reproduce Caminar y Rayo.
    /// Los dos objetos y sus jerarquías permanecen activos; solo se alternan las mallas del cuerpo.
    /// </summary>
    public class BossAnimationDriver : MonoBehaviour
    {
        [SerializeField]
        private BossController _jefe;

        [SerializeField]
        private AtaquesArek _ataques;

        [SerializeField]
        private Animator _animator;

        [Header("Modelos")]
        [Tooltip("Raíz con Boss3DModel_V004Avatar: Idle, Mano y Mortero.")]
        [SerializeField]
        private GameObject _modeloBase;

        [Tooltip("Raíz con Jikotsu3DModel_V0016Avatar: Caminar y Rayo.")]
        [SerializeField]
        private GameObject _modelo0016;

        [SerializeField]
        private Animator _animator0016;

        [Header("Movimiento")]
        [SerializeField]
        private int _faseMinimaCaminar = 2;

        [SerializeField]
        private float _umbralMovimiento = 0.1f;

        [SerializeField]
        private float _suavizado = 0.15f;

        private const float VelocidadMaximaCaminando = 20f;
        private const float TiempoMaximoAtaque = 10f;
        private static readonly int MoviendoseId = Animator.StringToHash("Moviendose");
        private static readonly int ManoId = Animator.StringToHash("Mano");
        private static readonly int RayoId = Animator.StringToHash("Rayo");
        private static readonly int MorteroId = Animator.StringToHash("Mortero");
        private static readonly int VelocidadAtaqueId = Animator.StringToHash("VelocidadAtaque");
        private static readonly int IdleId = Animator.StringToHash("Idle");

        private Vector3 _ultimaPosicion;
        private float _tiempoCambioMovimiento;
        private float _finAtaqueBase;
        private float _finRayo;
        private int _estadoAtaqueBase;
        private bool _moviendose;
        private bool _ataqueBaseActivo;
        private bool _rayoActivo;
        private bool _ataqueBaseIniciado;
        private bool _rayoIniciado;
        private bool _modelo0016Visible;
        private Renderer[] _renderersBase;
        private Renderer[] _renderers0016;
        private bool[] _renderersBaseOriginales;
        private bool[] _renderers0016Originales;
        private Transform[] _huesosOjosBase;
        private Transform[] _huesosOjos0016;

        private void Awake()
        {
            if (_jefe == null)
                _jefe = GetComponent<BossController>();
            if (_ataques == null)
                _ataques = GetComponent<AtaquesArek>();
            if (_animator == null && _modeloBase != null)
                _animator = _modeloBase.GetComponentInChildren<Animator>(true);
            if (_animator == null)
                _animator = GetComponentInChildren<Animator>();
            if (_modeloBase == null && _animator != null)
                _modeloBase = _animator.gameObject;
            if (_animator0016 == null && _modelo0016 != null)
                _animator0016 = _modelo0016.GetComponentInChildren<Animator>(true);

            GuardarRenderers(_modeloBase, out _renderersBase, out _renderersBaseOriginales);
            GuardarRenderers(_modelo0016, out _renderers0016, out _renderers0016Originales);
            PrepararHuesosOjos();

            // No desactivamos las raíces ni movemos hijos: así los rigs y sus VFX no se
            // destruyen ni quedan congelados. Solo se muestra el paquete visual del rig activo.
            if (_modeloBase != null)
                _modeloBase.SetActive(true);
            if (_modelo0016 != null)
                _modelo0016.SetActive(true);
            SincronizarRaiz0016();
            MostrarRenderers(_renderersBase, _renderersBaseOriginales, true);
            MostrarRenderers(_renderers0016, _renderers0016Originales, false);
            _modelo0016Visible = false;
            _ultimaPosicion = transform.position;
        }

        private void LateUpdate()
        {
            if (!_modelo0016Visible || _huesosOjosBase == null || _huesosOjos0016 == null)
                return;

            // Los HitZone siguen ligados al rig base para mantener su NetworkBehaviour, pero
            // sus huesos oculares copian el pose del Avatar 0016 que realmente está animándose.
            bool seMovieronHuesos = false;
            for (int i = 0; i < _huesosOjosBase.Length; i++)
            {
                Transform destino = _huesosOjosBase[i];
                Transform origen = _huesosOjos0016[i];
                if (destino == null || origen == null)
                    continue;
                destino.SetPositionAndRotation(origen.position, origen.rotation);
                seMovieronHuesos = true;
                if (destino.parent != null)
                {
                    Vector3 escalaPadre = destino.parent.lossyScale;
                    Vector3 escalaMundo = origen.lossyScale;
                    destino.localScale = new Vector3(
                        DividirEscala(escalaMundo.x, escalaPadre.x, destino.localScale.x),
                        DividirEscala(escalaMundo.y, escalaPadre.y, destino.localScale.y),
                        DividirEscala(escalaMundo.z, escalaPadre.z, destino.localScale.z)
                    );
                }
            }
            if (seMovieronHuesos)
                Physics.SyncTransforms();
        }

        private static float DividirEscala(float valorMundo, float escalaPadre, float respaldo) =>
            Mathf.Abs(escalaPadre) > 0.0001f ? valorMundo / escalaPadre : respaldo;

        private void OnEnable()
        {
            if (_ataques != null)
                _ataques.AtaqueLanzado += AlLanzarAtaque;
        }

        private void OnDisable()
        {
            if (_ataques != null)
                _ataques.AtaqueLanzado -= AlLanzarAtaque;
            _ataqueBaseActivo = false;
            _rayoActivo = false;
            AplicarModelo(false);
        }

        private void AlLanzarAtaque(BossAttackKind ataque, float velocidad)
        {
            if (ataque == BossAttackKind.Especial)
            {
                if (_animator0016 == null)
                    return;
                _animator0016.SetBool(MoviendoseId, false);
                _animator0016.SetFloat(VelocidadAtaqueId, velocidad);
                _animator0016.ResetTrigger(RayoId);
                _animator0016.SetTrigger(RayoId);
                _rayoActivo = true;
                _rayoIniciado = false;
                _finRayo = Time.time + TiempoMaximoAtaque;
                AplicarModelo(true);
                return;
            }

            if (ataque != BossAttackKind.Basico && ataque != BossAttackKind.InstaKill)
                return;

            if (_animator == null)
                return;
            _animator.SetBool(MoviendoseId, false);
            _animator.SetFloat(VelocidadAtaqueId, velocidad);
            int trigger = ataque == BossAttackKind.Basico ? ManoId : MorteroId;
            _animator.ResetTrigger(trigger);
            _animator.SetTrigger(trigger);
            _ataqueBaseActivo = true;
            _ataqueBaseIniciado = false;
            _estadoAtaqueBase = ataque == BossAttackKind.Basico ? ManoId : MorteroId;
            _finAtaqueBase = Time.time + TiempoMaximoAtaque;
            AplicarModelo(false);
        }

        private void Update()
        {
            ActualizarMovimiento();
            ActualizarFinAtaques();

            bool caminarEn0016 =
                _modelo0016 != null
                && _animator0016 != null
                && _moviendose
                && !_ataqueBaseActivo
                && !_rayoActivo;
            if (_animator != null)
                _animator.SetBool(MoviendoseId, false);
            if (_animator0016 != null)
                _animator0016.SetBool(MoviendoseId, caminarEn0016);

            // Rayo y caminar comparten el FBX 0016. Al parar, esperamos a que el Animator
            // termine Caminar y vuelva a Idle antes de mostrar el rig base.
            bool debeMostrar0016 = _rayoActivo || caminarEn0016;
            if (!debeMostrar0016 && _modelo0016Visible && !EstaEnIdle(_animator0016))
                debeMostrar0016 = true;

            if (_ataqueBaseActivo)
                debeMostrar0016 = false;
            AplicarModelo(debeMostrar0016);
        }

        private void ActualizarMovimiento()
        {
            Vector3 delta = transform.position - _ultimaPosicion;
            delta.y = 0f;
            _ultimaPosicion = transform.position;
            float velocidad = Time.deltaTime > 0f ? delta.magnitude / Time.deltaTime : 0f;
            bool puedeCaminar = _jefe != null && _jefe.Fase.Value >= _faseMinimaCaminar;
            bool deseaCaminar =
                puedeCaminar
                && velocidad <= VelocidadMaximaCaminando
                && velocidad > _umbralMovimiento;

            if (deseaCaminar == _moviendose)
            {
                _tiempoCambioMovimiento = 0f;
                return;
            }

            _tiempoCambioMovimiento += Time.deltaTime;
            if (_tiempoCambioMovimiento < _suavizado)
                return;
            _moviendose = deseaCaminar;
            _tiempoCambioMovimiento = 0f;
        }

        private void ActualizarFinAtaques()
        {
            if (
                _ataqueBaseActivo
                && AtaqueTermino(
                    _animator,
                    _estadoAtaqueBase,
                    ref _ataqueBaseIniciado,
                    _finAtaqueBase
                )
            )
                _ataqueBaseActivo = false;

            if (_rayoActivo && AtaqueTermino(_animator0016, RayoId, ref _rayoIniciado, _finRayo))
                _rayoActivo = false;
        }

        private static bool AtaqueTermino(
            Animator animator,
            int estadoAtaque,
            ref bool iniciado,
            float limite
        )
        {
            if (Time.time >= limite)
                return true;
            if (animator == null || !animator.isActiveAndEnabled || animator.layerCount == 0)
                return false;

            AnimatorStateInfo actual = animator.GetCurrentAnimatorStateInfo(0);
            if (actual.shortNameHash == estadoAtaque)
            {
                iniciado = true;
                return false;
            }

            if (animator.IsInTransition(0))
            {
                AnimatorStateInfo siguiente = animator.GetNextAnimatorStateInfo(0);
                if (siguiente.shortNameHash == estadoAtaque)
                {
                    iniciado = true;
                    return false;
                }
                if (iniciado && siguiente.shortNameHash == IdleId)
                    return false;
            }

            return iniciado && actual.shortNameHash == IdleId;
        }

        private static bool EstaEnIdle(Animator animator)
        {
            if (animator == null || !animator.isActiveAndEnabled || animator.layerCount == 0)
                return true;

            if (animator.IsInTransition(0))
                return false;

            return animator.GetCurrentAnimatorStateInfo(0).shortNameHash == IdleId;
        }

        private void AplicarModelo(bool usar0016)
        {
            if (usar0016 && (_modelo0016 == null || _animator0016 == null))
                usar0016 = false;
            if (_modelo0016Visible == usar0016)
                return;
            if (usar0016)
                SincronizarRaiz0016();
            _modelo0016Visible = usar0016;
            MostrarRenderers(_renderersBase, _renderersBaseOriginales, !usar0016);
            MostrarRenderers(_renderers0016, _renderers0016Originales, usar0016);

            var ojos = GetComponentInChildren<OjosArekVisual>(true);
            GameObject modelo = usar0016 ? _modelo0016 : _modeloBase;
            if (ojos != null && modelo != null)
                ojos.CambiarModelo(modelo.transform);
        }

        private void SincronizarRaiz0016()
        {
            if (_modeloBase == null || _modelo0016 == null)
                return;
            _modelo0016.transform.SetLocalPositionAndRotation(
                _modeloBase.transform.localPosition,
                _modeloBase.transform.localRotation
            );
            _modelo0016.transform.localScale = _modeloBase.transform.localScale;
        }

        private void PrepararHuesosOjos()
        {
            HitZone[] zonas = _jefe != null ? _jefe.HitZones : null;
            if (zonas == null || zonas.Length == 0)
                zonas = GetComponentsInChildren<HitZone>(true);
            if (zonas == null || zonas.Length == 0 || _modeloBase == null || _modelo0016 == null)
                return;

            Transform[] huesosAlternos = _modelo0016.GetComponentsInChildren<Transform>(true);
            var baseList = new List<Transform>(zonas.Length);
            var alternoList = new List<Transform>(zonas.Length);
            foreach (HitZone zona in zonas)
            {
                if (zona == null || zona.transform.parent == null)
                    continue;
                Transform huesoBase = zona.transform.parent;
                Transform mejorPar = null;
                int mejorPuntaje = -1;
                foreach (Transform huesoAlterno in huesosAlternos)
                {
                    if (huesoAlterno == null || huesoAlterno.name != huesoBase.name)
                        continue;
                    int puntaje = PuntuarRutaEquivalente(
                        huesoBase,
                        huesoAlterno,
                        _modeloBase.transform,
                        _modelo0016.transform
                    );
                    if (puntaje > mejorPuntaje)
                    {
                        mejorPar = huesoAlterno;
                        mejorPuntaje = puntaje;
                    }
                }

                if (mejorPar == null)
                    continue;
                baseList.Add(huesoBase);
                alternoList.Add(mejorPar);
            }

            _huesosOjosBase = baseList.ToArray();
            _huesosOjos0016 = alternoList.ToArray();
            if (_huesosOjosBase.Length != zonas.Length)
                Debug.LogWarning(
                    $"[BossAnimationDriver] Se enlazaron {_huesosOjosBase.Length}/{zonas.Length} huesos de ojos entre los FBX."
                );
        }

        private static int PuntuarRutaEquivalente(
            Transform huesoBase,
            Transform huesoAlterno,
            Transform raizBase,
            Transform raizAlterna
        )
        {
            int puntaje = 0;
            Transform a = huesoBase;
            Transform b = huesoAlterno;
            while (a != null && b != null && a != raizBase && b != raizAlterna)
            {
                if (a.name != b.name)
                    break;
                puntaje++;
                a = a.parent;
                b = b.parent;
            }
            return puntaje;
        }

        private static void GuardarRenderers(
            GameObject raiz,
            out Renderer[] renderers,
            out bool[] originales
        )
        {
            renderers =
                raiz != null ? raiz.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
            originales = new bool[renderers.Length];
            for (int i = 0; i < renderers.Length; i++)
                originales[i] = renderers[i] != null && renderers[i].enabled;
        }

        private static void MostrarRenderers(Renderer[] renderers, bool[] originales, bool visibles)
        {
            if (renderers == null || originales == null)
                return;
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] != null)
                    renderers[i].enabled = visibles && originales[i];
        }
    }
}
