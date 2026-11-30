using System.Collections.Generic;
using NUnit.Framework;
using TDOM.Gameplay.Combat;

namespace TDOM.Tests.EditMode
{
    public class BarreraAnimadaTests
    {
        private const float Despliegue = 0.25f;
        private const float Guardado = 0.2f;
        private const float Ruptura = 0.75f;
        private const float UmbralParpadeo = 0.25f;
        private const float Dt60 = 1f / 60f;

        private static BarreraAnimada Crear() =>
            new BarreraAnimada(Despliegue, Guardado, Ruptura, UmbralParpadeo);

        private static BarreraAnimada Activa()
        {
            var barrera = Crear();
            barrera.Activar();
            barrera.Tick(Despliegue, 1f);
            return barrera;
        }

        [Test]
        public void al_activarse_se_despliega_y_luego_queda_activa()
        {
            var barrera = Crear();
            barrera.Activar();

            Assert.AreEqual(FaseBarrera.Desplegando, barrera.Fase);
            barrera.Tick(Despliegue, 1f);
            Assert.AreEqual(FaseBarrera.Activa, barrera.Fase);
        }

        [Test]
        public void al_soltarla_se_guarda_sin_romperse()
        {
            var barrera = Activa();

            barrera.Desactivar();

            Assert.AreEqual(FaseBarrera.Guardando, barrera.Fase);
            barrera.Tick(Guardado, 1f);
            Assert.AreEqual(FaseBarrera.Oculta, barrera.Fase);
        }

        [Test]
        public void los_golpes_la_agrietan_segun_la_energia_perdida()
        {
            var barrera = Activa();

            barrera.RegistrarGolpe(0.7f);
            Assert.AreEqual(0.3f, barrera.Grietas, 1e-5f);
            barrera.RegistrarGolpe(0.4f);
            Assert.AreEqual(0.6f, barrera.Grietas, 1e-5f);
        }

        [Test]
        public void las_grietas_no_retroceden_si_la_energia_sube()
        {
            var barrera = Activa();
            barrera.RegistrarGolpe(0.4f);

            barrera.RegistrarGolpe(0.9f);

            Assert.AreEqual(0.6f, barrera.Grietas, 1e-5f);
        }

        [Test]
        public void con_poca_energia_y_sin_golpes_parpadea()
        {
            var barrera = Activa();

            barrera.Tick(Dt60, UmbralParpadeo - 0.01f);

            Assert.IsTrue(barrera.Parpadeando);
        }

        [Test]
        public void agrietada_no_parpadea_aunque_tenga_poca_energia()
        {
            var barrera = Activa();
            barrera.RegistrarGolpe(0.1f);

            barrera.Tick(Dt60, 0.1f);

            Assert.IsFalse(barrera.Parpadeando);
        }

        [Test]
        public void romper_interrumpe_el_guardado_y_termina_oculta()
        {
            var barrera = Activa();
            barrera.Desactivar();

            barrera.Romper();

            Assert.AreEqual(FaseBarrera.Rompiendo, barrera.Fase);
            barrera.Tick(Ruptura, 0f);
            Assert.AreEqual(FaseBarrera.Oculta, barrera.Fase);
        }

        [Test]
        public void desactivar_durante_la_ruptura_no_la_cambia_a_guardado()
        {
            var barrera = Activa();
            barrera.Romper();

            barrera.Desactivar();

            Assert.AreEqual(FaseBarrera.Rompiendo, barrera.Fase);
        }

        [TestCase(0f, 0.5f, true, true)]
        [TestCase(0.4f, 0.6f, true, false)]
        [TestCase(0.1f, 0.2f, false, true)]
        [TestCase(0.1f, 0.2f, true, false)]
        [TestCase(0.5f, 0.6f, false, false)]
        public void se_rompe_si_se_agota_o_si_ya_parpadeaba_al_recibir_el_golpe(
            float tras,
            float antes,
            bool golpeada,
            bool esperado
        )
        {
            Assert.AreEqual(
                esperado,
                BarreraAnimada.DebeRomperse(tras, antes, golpeada, UmbralParpadeo)
            );
        }

        [Test]
        public void con_dt_fijo_dos_simulaciones_dan_el_mismo_progreso()
        {
            List<float> Simular()
            {
                var barrera = Crear();
                barrera.Activar();
                var progreso = new List<float>();
                for (int i = 0; i < 30; i++)
                {
                    barrera.Tick(Dt60, 1f);
                    progreso.Add(barrera.Progreso);
                }
                return progreso;
            }

            CollectionAssert.AreEqual(Simular(), Simular());
        }
    }
}
