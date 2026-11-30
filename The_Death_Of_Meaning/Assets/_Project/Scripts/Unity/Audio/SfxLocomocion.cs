using TDOM.Data;
using TDOM.Gameplay.Vfx;
using UnityEngine;

namespace TDOM.Unity.Audio
{
    public sealed class SfxLocomocion : MonoBehaviour
    {
        [SerializeField]
        private SfxRed _red;

        [SerializeField]
        private SfxBanco _dash;

        [SerializeField]
        private SfxBanco _dashAire;

        [SerializeField]
        private SfxBanco _gancho;

        [SerializeField]
        private SfxBanco _salto;

        [SerializeField]
        private SfxBanco _aterrizaje;

        [SerializeField]
        private SfxBanco _dobleSalto;

        [SerializeField]
        private SfxBanco _embestidaArranque;

        [SerializeField]
        private SfxBanco _embestidaAvance;

        [SerializeField]
        private SfxBanco _embestidaFinal;

        [Header("Pasos")]
        [SerializeField]
        private SfxBanco[] _caminar = new SfxBanco[0];

        [SerializeField]
        private SfxBanco[] _correr = new SfxBanco[0];

        [SerializeField]
        private SfxBanco _pararCaminar;

        [SerializeField]
        private SfxBanco _pararCorrer;

        [SerializeField]
        private SfxBanco _downeo;

        private readonly DetectorFinEmbestida _finEmbestida = new DetectorFinEmbestida();
        private SfxBanco _pasosActuales;
        private SfxBanco _ultimoCaminar;
        private SfxBanco _ultimoCorrer;
        private bool _moviaAntes;
        private bool _corriaAntes;

        private void Awake()
        {
            if (_red == null)
                _red = GetComponentInParent<SfxRed>();
        }

        public void Dash(bool enSuelo) =>
            ReproducirSiExiste(enSuelo || _dashAire == null ? _dash : _dashAire);

        public void Gancho() => ReproducirSiExiste(_gancho);

        public void Salto() => ReproducirSiExiste(_salto);

        public void Aterrizaje() => ReproducirSiExiste(_aterrizaje);

        public void DobleSalto() => ReproducirSiExiste(_dobleSalto);

        public void ActualizarPasos(
            bool enSuelo,
            bool corriendo,
            float velocidadHorizontal,
            bool reproducirParada = true
        )
        {
            bool seMueve = enSuelo && velocidadHorizontal > 0.5f;
            if (!seMueve)
            {
                DetenerPasos();
                if (_moviaAntes && enSuelo && reproducirParada)
                    ReproducirSiExiste(_corriaAntes ? _pararCorrer : _pararCaminar);

                _moviaAntes = false;
                return;
            }

            SfxBanco[] bancos = corriendo ? _correr : _caminar;
            if (_moviaAntes && _corriaAntes == corriendo && _pasosActuales != null)
                return;

            DetenerPasos();
            _pasosActuales = Elegir(bancos, corriendo ? _ultimoCorrer : _ultimoCaminar);
            if (_pasosActuales != null)
            {
                ReproducirSiExiste(_pasosActuales);
                if (corriendo)
                    _ultimoCorrer = _pasosActuales;
                else
                    _ultimoCaminar = _pasosActuales;
            }

            _moviaAntes = true;
            _corriaAntes = corriendo;
        }

        public void Downeo()
        {
            DetenerPasos();
            _moviaAntes = false;
            ReproducirSiExiste(_downeo);
        }

        public void EmbestidaInicio()
        {
            ReproducirSiExiste(_embestidaArranque);
            ReproducirSiExiste(_embestidaAvance);
        }

        public void ActualizarEmbestida(bool activa)
        {
            _finEmbestida.Actualizar(activa);
            if (!_finEmbestida.Termino)
                return;

            if (_red != null && _embestidaAvance != null)
                _red.Detener(_embestidaAvance);
            ReproducirSiExiste(_embestidaFinal);
        }

        private void ReproducirSiExiste(SfxBanco banco)
        {
            if (_red != null && banco != null)
                _red.ReproducirEnEmisor(banco);
        }

        private void DetenerPasos()
        {
            if (_red != null && _pasosActuales != null)
                _red.Detener(_pasosActuales);
            _pasosActuales = null;
        }

        private static SfxBanco Elegir(SfxBanco[] bancos, SfxBanco anterior)
        {
            if (bancos == null || bancos.Length == 0)
                return null;

            int inicio = Random.Range(0, bancos.Length);
            SfxBanco alternativa = null;
            for (int i = 0; i < bancos.Length; i++)
            {
                SfxBanco banco = bancos[(inicio + i) % bancos.Length];
                if (banco != null)
                {
                    if (banco != anterior)
                        return banco;
                    alternativa = banco;
                }
            }

            return alternativa;
        }
    }
}
