using NUnit.Framework;
using TDOM.Gameplay.Core;

namespace TDOM.Tests.EditMode
{
    public class PistaTutorialTests
    {
        private const float TiempoParaInsistir = 12f;
        private const float Dt60 = 1f / 60f;

        [Test]
        public void lejos_del_objetivo_la_pista_no_se_ve()
        {
            var pista = new PistaTutorial(TiempoParaInsistir);

            Assert.AreEqual(EstadoPistaTutorial.Oculta, pista.Tick(Dt60, false, false));
        }

        [Test]
        public void al_acercarse_aparece_el_boton()
        {
            var pista = new PistaTutorial(TiempoParaInsistir);

            Assert.AreEqual(EstadoPistaTutorial.Visible, pista.Tick(Dt60, true, false));
        }

        [Test]
        public void si_se_queda_atascado_la_pista_insiste()
        {
            var pista = new PistaTutorial(TiempoParaInsistir);
            pista.Tick(TiempoParaInsistir - Dt60, true, false);

            Assert.AreEqual(EstadoPistaTutorial.Insistente, pista.Tick(Dt60, true, false));
        }

        [Test]
        public void alejarse_reinicia_la_espera()
        {
            var pista = new PistaTutorial(TiempoParaInsistir);
            pista.Tick(TiempoParaInsistir - Dt60, true, false);
            pista.Tick(Dt60, false, false);

            Assert.AreEqual(EstadoPistaTutorial.Visible, pista.Tick(Dt60, true, false));
        }

        [Test]
        public void completado_el_objetivo_la_pista_desaparece()
        {
            var pista = new PistaTutorial(TiempoParaInsistir);
            pista.Tick(TiempoParaInsistir, true, false);

            Assert.AreEqual(EstadoPistaTutorial.Oculta, pista.Tick(Dt60, true, true));
        }

        [Test]
        public void con_dt_fijo_dos_simulaciones_insisten_en_el_mismo_cuadro()
        {
            int Simular()
            {
                var pista = new PistaTutorial(TiempoParaInsistir);
                for (int cuadro = 1; cuadro < 2000; cuadro++)
                    if (pista.Tick(Dt60, true, false) == EstadoPistaTutorial.Insistente)
                        return cuadro;
                return -1;
            }

            int primera = Simular();
            Assert.Greater(primera, 0);
            Assert.AreEqual(primera, Simular());
        }
    }
}
