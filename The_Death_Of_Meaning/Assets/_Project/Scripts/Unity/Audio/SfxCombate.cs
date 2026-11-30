using TDOM.Data;
using TDOM.Gameplay.Audio;
using UnityEngine;

namespace TDOM.Unity.Audio
{
    public sealed class SfxCombate : MonoBehaviour
    {
        [SerializeField]
        private SfxRed _red;

        [SerializeField]
        private SfxBanco _ataqueNormal;

        [SerializeField]
        private SfxBanco[] _golpesCombo = new SfxBanco[0];

        [SerializeField]
        private SfxBanco _capaGolpe;

        [SerializeField]
        private SfxBanco _disparo;

        [SerializeField]
        private SfxBanco _disparoCargado;

        [SerializeField]
        private SfxBanco _cargaLoop;

        [SerializeField]
        private SfxBanco _liberacionCargado;

        [Header("Voces de personaje")]
        [SerializeField]
        private SfxBanco[] _vocesAtaque = new SfxBanco[0];

        [SerializeField]
        private SfxBanco _vozDanio;

        [SerializeField]
        private SfxBanco _vozMuerte;

        private bool _cargando;
        private int _ultimaVozAtaque = -1;

        private void Awake()
        {
            if (_red == null)
                _red = GetComponentInParent<SfxRed>();
        }

        public void Golpe(int comboIndex)
        {
            VozAtaque();
            int elegido = SfxPorIndice.Elegir(comboIndex, _golpesCombo.Length);
            bool hayCombo = elegido != SfxPorIndice.SinSfx && _golpesCombo[elegido] != null;
            ReproducirSiExiste(hayCombo ? _golpesCombo[elegido] : _ataqueNormal);
            ReproducirSiExiste(_capaGolpe);
        }

        public void Disparo(Vector3 origen, bool cargado)
        {
            VozAtaque();
            SfxBanco banco = cargado ? _disparoCargado : _disparo;
            if (_red != null && banco != null)
                _red.Reproducir(banco, origen);
        }

        public void Carga(bool activa)
        {
            if (_red == null || _cargaLoop == null || activa == _cargando)
                return;

            _cargando = activa;
            if (activa)
                _red.ReproducirEnEmisor(_cargaLoop);
            else
                _red.Detener(_cargaLoop);
        }

        public void LiberacionCargado()
        {
            Carga(false);
            VozAtaque();
            ReproducirSiExiste(_liberacionCargado);
        }

        public void VozDanio() => ReproducirSiExiste(_vozDanio);

        public void VozMuerte() => ReproducirSiExiste(_vozMuerte);

        private void VozAtaque()
        {
            if (_vocesAtaque == null || _vocesAtaque.Length == 0)
                return;

            int inicio = Random.Range(0, _vocesAtaque.Length);
            for (int i = 0; i < _vocesAtaque.Length; i++)
            {
                int indice = (inicio + i) % _vocesAtaque.Length;
                SfxBanco banco = _vocesAtaque[indice];
                if (banco == null)
                    continue;
                if (_vocesAtaque.Length > 1 && indice == _ultimaVozAtaque)
                    continue;

                _ultimaVozAtaque = indice;
                ReproducirSiExiste(banco);
                return;
            }
        }

        private void ReproducirSiExiste(SfxBanco banco)
        {
            if (_red != null && banco != null)
                _red.ReproducirEnEmisor(banco);
        }
    }
}
