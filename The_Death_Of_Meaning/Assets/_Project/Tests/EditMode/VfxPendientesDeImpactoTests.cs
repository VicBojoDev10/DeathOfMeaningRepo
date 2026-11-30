using System.Collections.Generic;
using NUnit.Framework;
using TDOM.Gameplay.Vfx;

namespace TDOM.Tests.EditMode
{
    public class VfxPendientesDeImpactoTests
    {
        private const string Corte = "corte";
        private const string Estrellas = "estrellas";

        [Test]
        public void entrega_los_efectos_del_golpe_cuando_se_confirma()
        {
            var pendientes = new VfxPendientesDeImpacto<string>();
            var salida = new List<string>();
            int golpe = pendientes.IniciarGolpe();
            pendientes.Agregar(Corte);
            pendientes.Agregar(Estrellas);

            Assert.IsTrue(pendientes.Confirmar(golpe, salida));
            CollectionAssert.AreEqual(new[] { Corte, Estrellas }, salida);
        }

        [Test]
        public void sin_confirmacion_no_se_entrega_nada()
        {
            var pendientes = new VfxPendientesDeImpacto<string>();
            pendientes.IniciarGolpe();
            pendientes.Agregar(Corte);

            Assert.AreEqual(1, pendientes.Cantidad);
        }

        [Test]
        public void solo_se_entrega_una_vez_aunque_el_golpe_toque_varias_zonas()
        {
            var pendientes = new VfxPendientesDeImpacto<string>();
            var salida = new List<string>();
            int golpe = pendientes.IniciarGolpe();
            pendientes.Agregar(Corte);

            pendientes.Confirmar(golpe, salida);

            Assert.IsFalse(pendientes.Confirmar(golpe, salida));
            Assert.IsEmpty(salida);
        }

        [Test]
        public void ignora_la_confirmacion_de_un_golpe_anterior()
        {
            var pendientes = new VfxPendientesDeImpacto<string>();
            var salida = new List<string>();
            int anterior = pendientes.IniciarGolpe();
            pendientes.Agregar(Corte);
            pendientes.IniciarGolpe();
            pendientes.Agregar(Estrellas);

            Assert.IsFalse(pendientes.Confirmar(anterior, salida));
            Assert.AreEqual(1, pendientes.Cantidad);
        }

        [Test]
        public void un_golpe_nuevo_descarta_los_pendientes_que_no_conectaron()
        {
            var pendientes = new VfxPendientesDeImpacto<string>();
            var salida = new List<string>();
            pendientes.IniciarGolpe();
            pendientes.Agregar(Corte);
            int nuevo = pendientes.IniciarGolpe();
            pendientes.Agregar(Estrellas);

            pendientes.Confirmar(nuevo, salida);

            CollectionAssert.AreEqual(new[] { Estrellas }, salida);
        }

        [Test]
        public void no_confirma_un_golpe_sin_efectos()
        {
            var pendientes = new VfxPendientesDeImpacto<string>();
            var salida = new List<string>();
            int golpe = pendientes.IniciarGolpe();

            Assert.IsFalse(pendientes.Confirmar(golpe, salida));
        }

        [Test]
        public void descartar_vacia_los_pendientes()
        {
            var pendientes = new VfxPendientesDeImpacto<string>();
            var salida = new List<string>();
            int golpe = pendientes.IniciarGolpe();
            pendientes.Agregar(Corte);
            pendientes.Descartar();

            Assert.AreEqual(0, pendientes.Cantidad);
            Assert.IsFalse(pendientes.Confirmar(golpe, salida));
        }
    }
}
