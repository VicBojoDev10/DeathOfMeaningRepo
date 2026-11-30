using System;

namespace TDOM.Gameplay.Combat
{
    public enum FaseBarrera
    {
        Oculta,
        Desplegando,
        Activa,
        Guardando,
        Rompiendo,
    }

    public sealed class BarreraAnimada
    {
        private readonly float _duracionDespliegue;
        private readonly float _duracionGuardado;
        private readonly float _duracionRuptura;
        private readonly float _umbralParpadeo;
        private float _tiempoEnFase;

        public BarreraAnimada(
            float duracionDespliegue,
            float duracionGuardado,
            float duracionRuptura,
            float umbralParpadeo
        )
        {
            _duracionDespliegue = Math.Max(0f, duracionDespliegue);
            _duracionGuardado = Math.Max(0f, duracionGuardado);
            _duracionRuptura = Math.Max(0f, duracionRuptura);
            _umbralParpadeo = Math.Max(0f, umbralParpadeo);
        }

        public FaseBarrera Fase { get; private set; } = FaseBarrera.Oculta;
        public float Grietas { get; private set; }
        public bool Parpadeando { get; private set; }

        public float Progreso =>
            Fase switch
            {
                FaseBarrera.Desplegando => Fraccion(_duracionDespliegue),
                FaseBarrera.Guardando => Fraccion(_duracionGuardado),
                FaseBarrera.Rompiendo => Fraccion(_duracionRuptura),
                FaseBarrera.Activa => 1f,
                _ => 0f,
            };

        public bool Visible => Fase != FaseBarrera.Oculta;

        public void Activar()
        {
            Grietas = 0f;
            Parpadeando = false;
            Cambiar(FaseBarrera.Desplegando);
        }

        public void Desactivar()
        {
            if (Fase == FaseBarrera.Desplegando || Fase == FaseBarrera.Activa)
                Cambiar(FaseBarrera.Guardando);
        }

        public void Romper()
        {
            if (Fase != FaseBarrera.Oculta && Fase != FaseBarrera.Rompiendo)
                Cambiar(FaseBarrera.Rompiendo);
        }

        public void RegistrarGolpe(float fraccionEnergia) =>
            Grietas = Math.Max(Grietas, 1f - Math.Clamp(fraccionEnergia, 0f, 1f));

        public static bool DebeRomperse(
            float fraccionTrasGolpe,
            float fraccionAntesDelGolpe,
            bool golpeadaDesdeQueSeActivo,
            float umbralParpadeo
        ) =>
            fraccionTrasGolpe <= 0f
            || (!golpeadaDesdeQueSeActivo && fraccionAntesDelGolpe < umbralParpadeo);

        public void Tick(float dt, float fraccionEnergia)
        {
            _tiempoEnFase += Math.Max(0f, dt);
            Parpadeando =
                Fase == FaseBarrera.Activa && Grietas <= 0f && fraccionEnergia < _umbralParpadeo;

            if (Fase == FaseBarrera.Desplegando && _tiempoEnFase >= _duracionDespliegue)
                Cambiar(FaseBarrera.Activa);
            else if (
                (Fase == FaseBarrera.Guardando && _tiempoEnFase >= _duracionGuardado)
                || (Fase == FaseBarrera.Rompiendo && _tiempoEnFase >= _duracionRuptura)
            )
                Cambiar(FaseBarrera.Oculta);
        }

        private void Cambiar(FaseBarrera fase)
        {
            Fase = fase;
            _tiempoEnFase = 0f;
            if (fase != FaseBarrera.Activa)
                Parpadeando = false;
        }

        private float Fraccion(float duracion) =>
            duracion <= 0f ? 1f : Math.Clamp(_tiempoEnFase / duracion, 0f, 1f);
    }
}
