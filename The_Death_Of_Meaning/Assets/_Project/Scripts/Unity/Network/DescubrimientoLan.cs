using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using TDOM.Data;
using TDOM.Gameplay;
using UnityEngine;

namespace TDOM.Unity
{
    public sealed class DescubrimientoLan : MonoBehaviour
    {
        private const float IntervaloReintentoBusqueda = 2f;

        [SerializeField]
        private DescubrimientoLanProfile _perfil;

        private readonly ConcurrentQueue<(string mensaje, string ip)> _recibidos = new();
        private ListaPartidasLan _lista;
        private UdpClient _emisor;
        private UdpClient _receptor;
        private byte[] _anuncio;
        private List<IPAddress> _destinosAnuncio;
        private string _ultimoResumenDestinos;
        private float _siguienteAnuncio;
        private float _siguienteReintentoBusqueda;
        private volatile bool _recepcionFallida;
        private bool _busquedaSolicitada;

        public event Action<IReadOnlyList<PartidaLan>> PartidasCambiaron;

        public DescubrimientoLanProfile Perfil => _perfil;

        public IReadOnlyList<PartidaLan> Partidas =>
            _lista != null ? _lista.Partidas : Array.Empty<PartidaLan>();

        public bool Buscando => _receptor != null;

        private void Awake() => _lista = new ListaPartidasLan(_perfil.Caducidad);

        public void EstablecerAnuncio(bool anunciar, ushort puertoPartida)
        {
            if (!anunciar)
            {
                CerrarEmisor();
                _destinosAnuncio = null;
                _ultimoResumenDestinos = null;
                return;
            }
            if (_emisor != null)
                return;
            _anuncio = Encoding.UTF8.GetBytes(
                AnuncioPartidaLan.Codificar(Environment.MachineName, puertoPartida)
            );
            _puertoAnuncio = puertoPartida;
            _emisor = new UdpClient { EnableBroadcast = true };
            _siguienteAnuncio = 0f;
            ActualizarDestinosAnuncio();
        }

        public void IniciarBusqueda()
        {
            _busquedaSolicitada = true;
            AbrirReceptor();
        }

        private void AbrirReceptor()
        {
            if (_receptor != null || !_busquedaSolicitada)
                return;

            UdpClient receptor = null;
            try
            {
                receptor = new UdpClient { EnableBroadcast = true };
                receptor.Client.ExclusiveAddressUse = false;
                receptor.Client.SetSocketOption(
                    SocketOptionLevel.Socket,
                    SocketOptionName.ReuseAddress,
                    true
                );
                receptor.Client.Bind(new IPEndPoint(IPAddress.Any, _perfil.PuertoDescubrimiento));
                _receptor = receptor;
                receptor.BeginReceive(AlRecibir, receptor);
                _recepcionFallida = false;
                Debug.Log(
                    $"[DescubrimientoLan] Buscando anfitriones por UDP {_perfil.PuertoDescubrimiento}."
                );
            }
            catch (SocketException e)
            {
                Debug.LogWarning($"[DescubrimientoLan] No se pudo escuchar partidas: {e.Message}");
                _siguienteReintentoBusqueda = Time.unscaledTime + IntervaloReintentoBusqueda;
                CerrarReceptor();
                receptor?.Close();
            }
        }

        public void DetenerBusqueda()
        {
            _busquedaSolicitada = false;
            _recepcionFallida = false;
            CerrarReceptor();
            while (_recibidos.TryDequeue(out _)) { }
            if (_lista.Limpiar())
                PartidasCambiaron?.Invoke(_lista.Partidas);
        }

        private void AlRecibir(IAsyncResult resultado)
        {
            var receptor = (UdpClient)resultado.AsyncState;
            try
            {
                var origen = new IPEndPoint(IPAddress.Any, 0);
                byte[] datos = receptor.EndReceive(resultado, ref origen);
                string mensaje = Encoding.UTF8.GetString(datos);
                _recibidos.Enqueue((mensaje, origen.Address.ToString()));
                receptor.BeginReceive(AlRecibir, receptor);
            }
            catch (ObjectDisposedException) { }
            catch (SocketException)
            {
                if (ReferenceEquals(_receptor, receptor))
                    _recepcionFallida = true;
            }
        }

        private void Update()
        {
            if (_recepcionFallida)
            {
                _recepcionFallida = false;
                CerrarReceptor();
                _siguienteReintentoBusqueda = Time.unscaledTime + IntervaloReintentoBusqueda;
            }

            if (
                _busquedaSolicitada
                && _receptor == null
                && Time.unscaledTime >= _siguienteReintentoBusqueda
            )
                AbrirReceptor();

            Anunciar();
            bool cambio = _lista.Tick(Time.unscaledDeltaTime);
            while (_recibidos.TryDequeue(out var recibido))
            {
                Debug.Log(
                    $"[DescubrimientoLan] Paquete LAN recibido desde {recibido.ip}: {recibido.mensaje}"
                );
                if (
                    !AnuncioPartidaLan.TryDecodificar(
                        recibido.mensaje,
                        recibido.ip,
                        out var partida
                    )
                )
                    continue;

                bool seRegistro = _lista.Registrar(partida);
                cambio |= seRegistro;
                if (seRegistro)
                    Debug.Log(
                        $"[DescubrimientoLan] Anfitrión encontrado: {partida.Nombre} ({partida.Ip}:{partida.Puerto})."
                    );
            }
            if (cambio)
                PartidasCambiaron?.Invoke(_lista.Partidas);
        }

        private void Anunciar()
        {
            if (_emisor == null || Time.unscaledTime < _siguienteAnuncio)
                return;
            _siguienteAnuncio = Time.unscaledTime + _perfil.IntervaloAnuncio;
            // El cable puede conectarse después de iniciar el host y Windows puede asignar
            // la dirección Ethernet unos segundos más tarde (por ejemplo, una APIPA).
            // Recalcular en cada anuncio evita quedarnos con las interfaces iniciales.
            ActualizarDestinosAnuncio();

            foreach (IPAddress destino in _destinosAnuncio)
            {
                try
                {
                    _emisor.Send(
                        _anuncio,
                        _anuncio.Length,
                        new IPEndPoint(destino, _perfil.PuertoDescubrimiento)
                    );
                }
                catch (SocketException e)
                {
                    Debug.LogWarning(
                        $"[DescubrimientoLan] No se pudo anunciar por {destino}: {e.Message}"
                    );
                }
            }
        }

        private void ActualizarDestinosAnuncio()
        {
            var destinos = ObtenerBroadcastsIpv4();
            if (!destinos.Contains(IPAddress.Broadcast))
                destinos.Add(IPAddress.Broadcast);

            _destinosAnuncio = destinos;
            string resumen = string.Join(", ", destinos);
            if (resumen == _ultimoResumenDestinos)
                return;

            _ultimoResumenDestinos = resumen;
            Debug.Log(
                $"[DescubrimientoLan] Anunciando {Environment.MachineName}:{_puertoAnuncio} por UDP {_perfil.PuertoDescubrimiento} a {resumen}."
            );
        }

        private ushort _puertoAnuncio;

        private static List<IPAddress> ObtenerBroadcastsIpv4()
        {
            var broadcasts = new HashSet<IPAddress>();
            NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
            Array.Sort(interfaces, (a, b) => PrioridadInterfaz(a).CompareTo(PrioridadInterfaz(b)));
            foreach (NetworkInterface interfaz in interfaces)
            {
                if (
                    interfaz.OperationalStatus != OperationalStatus.Up
                    || interfaz.NetworkInterfaceType == NetworkInterfaceType.Loopback
                )
                    continue;

                IPInterfaceProperties propiedades;
                try
                {
                    propiedades = interfaz.GetIPProperties();
                }
                catch (NetworkInformationException)
                {
                    continue;
                }

                foreach (UnicastIPAddressInformation direccion in propiedades.UnicastAddresses)
                {
                    if (
                        direccion.Address.AddressFamily != AddressFamily.InterNetwork
                        || direccion.IPv4Mask == null
                    )
                        continue;

                    byte[] ip = direccion.Address.GetAddressBytes();
                    byte[] mascara = direccion.IPv4Mask.GetAddressBytes();
                    var broadcast = new byte[4];
                    for (int i = 0; i < broadcast.Length; i++)
                        broadcast[i] = (byte)((ip[i] & mascara[i]) | (~mascara[i] & 0xff));

                    if (!direccion.Address.Equals(new IPAddress(broadcast)))
                        broadcasts.Add(new IPAddress(broadcast));
                }
            }

            return new List<IPAddress>(broadcasts);
        }

        private static int PrioridadInterfaz(NetworkInterface interfaz) =>
            interfaz.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 0 : 1;

        private void CerrarEmisor()
        {
            _emisor?.Close();
            _emisor = null;
        }

        private void CerrarReceptor()
        {
            _receptor?.Close();
            _receptor = null;
        }

        private void OnDestroy()
        {
            _busquedaSolicitada = false;
            CerrarEmisor();
            CerrarReceptor();
        }
    }
}
