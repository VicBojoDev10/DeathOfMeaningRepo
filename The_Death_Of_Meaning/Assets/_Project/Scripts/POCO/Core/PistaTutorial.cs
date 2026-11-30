using System;

namespace TDOM.Gameplay.Core
{
    public enum EstadoPistaTutorial
    {
        Oculta,
        Visible,
        Insistente,
    }

    public sealed class PistaTutorial
    {
        private readonly float _tiempoParaInsistir;
        private float _tiempoCerca;

        public PistaTutorial(float tiempoParaInsistir) =>
            _tiempoParaInsistir = Math.Max(0f, tiempoParaInsistir);

        public EstadoPistaTutorial Estado { get; private set; } = EstadoPistaTutorial.Oculta;

        public EstadoPistaTutorial Tick(float dt, bool cerca, bool completada)
        {
            if (completada || !cerca)
            {
                _tiempoCerca = 0f;
                Estado = EstadoPistaTutorial.Oculta;
                return Estado;
            }

            _tiempoCerca += Math.Max(0f, dt);
            Estado =
                _tiempoCerca >= _tiempoParaInsistir
                    ? EstadoPistaTutorial.Insistente
                    : EstadoPistaTutorial.Visible;
            return Estado;
        }
    }
}
