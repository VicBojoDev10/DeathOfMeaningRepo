using TDOM.Data;
using TDOM.Gameplay.Core;
using TDOM.Unity.Player;
using TMPro;
using Unity.Netcode;
using UnityEngine;

namespace TDOM.Unity.Level
{
    public sealed class GuiaTutorial : MonoBehaviour
    {
        private enum AccionTutorial
        {
            Golpe,
            Disparo,
            Gancho,
        }

        [SerializeField]
        private GuiaTutorialProfile _perfil;

        [SerializeField]
        private CharacterIds _personaje;

        [SerializeField]
        private AccionTutorial _accion;

        [SerializeField]
        private Transform _objetivo;

        [SerializeField]
        private Transform _zonaCercania;

        [SerializeField]
        private Renderer _completaAlOcultarse;

        [SerializeField]
        private TMP_Text _icono;

        [SerializeField]
        private TMP_Text _flecha;

        [SerializeField]
        private Light _brillo;

        private PistaTutorial _pista;
        private PlayerRoot _jugadorLocal;

        private void Awake()
        {
            _pista = new PistaTutorial(_perfil.TiempoParaInsistir);
            _icono.text = _accion switch
            {
                AccionTutorial.Disparo => _perfil.IconoDisparo,
                AccionTutorial.Gancho => _personaje == CharacterIds.Zendre
                    ? _perfil.IconoGanchoZendre
                    : _perfil.IconoGancho,
                _ => _perfil.IconoGolpe,
            };
            _flecha.text = _perfil.Flecha;
            _brillo.color =
                _personaje == CharacterIds.Ayla ? _perfil.ColorAyla : _perfil.ColorZendre;
            _brillo.range = _perfil.RangoBrillo;
            _flecha.color = _brillo.color;
            Mostrar(false, EstadoPistaTutorial.Oculta);
        }

        private void LateUpdate()
        {
            if (_objetivo == null)
                return;

            var jugador = JugadorLocal();
            bool esSuyo = jugador != null && jugador.CharacterId == _personaje;
            bool completada = _completaAlOcultarse != null && !_completaAlOcultarse.enabled;
            var zona = _zonaCercania != null ? _zonaCercania : _objetivo;
            bool cerca =
                esSuyo
                && (jugador.transform.position - zona.position).sqrMagnitude
                    <= _perfil.RadioVisible * _perfil.RadioVisible;

            var estado = _pista.Tick(Time.deltaTime, cerca, completada);
            Mostrar(esSuyo && !completada, estado);
        }

        private void Mostrar(bool brillo, EstadoPistaTutorial estado)
        {
            _brillo.enabled = brillo;
            _icono.enabled = estado != EstadoPistaTutorial.Oculta;
            _flecha.enabled = estado == EstadoPistaTutorial.Insistente;
            if (_objetivo == null)
                return;

            float onda = Mathf.Sin(Time.time * _perfil.FrecuenciaPulso * Mathf.PI * 2f);
            float pulso = 1f + onda * _perfil.AmplitudPulso;
            _brillo.intensity = _perfil.IntensidadBrillo * pulso;
            Vector3 sobreObjetivo = _objetivo.position + Vector3.up * _perfil.AlturaIcono;
            transform.position = sobreObjetivo;
            _brillo.transform.position = _objetivo.position;

            var camara = UnityEngine.Camera.main;
            if (camara != null)
            {
                Vector3 haciaCamara = (camara.transform.position - sobreObjetivo).normalized;
                transform.position = sobreObjetivo + haciaCamara * _perfil.AdelantoIcono;
                transform.rotation = Quaternion.LookRotation(-haciaCamara);
            }

            bool insiste = estado == EstadoPistaTutorial.Insistente;
            float escala = _perfil.EscalaIcono * (insiste ? _perfil.EscalaInsistente * pulso : 1f);
            _icono.transform.localScale = Vector3.one * escala;
            _flecha.transform.localPosition =
                Vector3.down * (_perfil.AlturaFlecha + Mathf.Abs(onda) * _perfil.AmplitudRebote);
        }

        private PlayerRoot JugadorLocal()
        {
            if (_jugadorLocal != null && _jugadorLocal.IsSpawned)
                return _jugadorLocal;
            _jugadorLocal = null;
            var cliente =
                NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClient : null;
            if (cliente == null)
                return null;
            foreach (var objeto in cliente.OwnedObjects)
                if (objeto != null && objeto.TryGetComponent(out _jugadorLocal))
                    return _jugadorLocal;
            return null;
        }
    }
}
