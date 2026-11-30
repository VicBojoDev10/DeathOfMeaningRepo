using System.Collections.Generic;

namespace TDOM.Gameplay.Vfx
{
    public sealed class VfxPendientesDeImpacto<T>
    {
        private readonly List<T> _pendientes = new List<T>();
        private int _golpeActual;
        private bool _confirmado;

        public int GolpeActual => _golpeActual;
        public int Cantidad => _pendientes.Count;

        public int IniciarGolpe()
        {
            _golpeActual++;
            _pendientes.Clear();
            _confirmado = false;
            return _golpeActual;
        }

        public void Agregar(T efecto) => _pendientes.Add(efecto);

        public bool Confirmar(int golpe, List<T> salida)
        {
            salida.Clear();
            if (golpe != _golpeActual || _confirmado || _pendientes.Count == 0)
                return false;

            _confirmado = true;
            salida.AddRange(_pendientes);
            _pendientes.Clear();
            return true;
        }

        public void Descartar() => _pendientes.Clear();
    }
}
