using System;
using System.Collections.Generic;
using TDOM.Data;
using TDOM.Gameplay.Combat;
using UnityEngine;
using UnityEngine.Rendering;

namespace TDOM.Unity.Vfx
{
    /// <summary>Panel curvo frontal de la barrera de Zendre, renderizado con el shader VfxBase.</summary>
    public sealed class BarreraVisual : MonoBehaviour
    {
        private const int Columnas = 36;
        private const int Filas = 8;
        private const int SegmentosAnillo = 48;
        private const float RadioInteriorAnillo = 0.82f;
        private const float AlturaAnillo = 0.05f;
        private const float AlturaInicialDespliegue = 0.35f;
        private const float EscalaInicialAnillo = 0.25f;
        private const float BrilloBase = 0.7f;
        private const float BrilloOnda = 1.6f;
        private const float AnchoBordeDespliegue = 0.08f;
        private const float BrilloMinimoParpadeo = 0.12f;
        private const float DisolucionSinGrietas = 1.01f;
        private const float DisolucionGrietasMaximas = 0.18f;
        private const float BrilloGrietas = 3f;
        private const float DestelloRuptura = 4f;
        private const float GravedadFragmentos = 9f;
        private const float GiroFragmentos = 540f;
        private const int TamanoTexturaGrietas = 512;
        private const int SemillaGrietas = 7;

        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int IntensidadId = Shader.PropertyToID("_Intensidad");
        private static readonly int DisolucionId = Shader.PropertyToID("_Disolucion");
        private static readonly int RuidoId = Shader.PropertyToID("_RuidoTex");

        private sealed class Onda
        {
            public float Angulo;
            public float Altura;
            public float Tiempo;
        }

        private sealed class Fragmento
        {
            public Transform Transform;
            public Vector3 Velocidad;
            public Vector3 Giro;
            public float Escala;
        }

        private readonly List<Onda> _ondas = new();
        private readonly List<Fragmento> _fragmentos = new();

        private BarrierProfile _perfil;
        private Func<float> _fraccionEnergia;
        private BarreraAnimada _animacion;
        private Transform _panel;
        private MeshRenderer _renderer;
        private MeshRenderer _rendererGrietas;
        private Transform _anillo;
        private MeshRenderer _rendererAnillo;
        private Transform _contenedorFragmentos;
        private Mesh _mesh;
        private Mesh _meshAnillo;
        private Mesh _meshFragmento;
        private Material _materialGrietas;
        private Texture2D _texturaGrietas;
        private Vector3[] _vertices;
        private Color[] _colores;
        private MaterialPropertyBlock _bloque;
        private MaterialPropertyBlock _bloqueGrietas;
        private MaterialPropertyBlock _bloqueAnillo;
        private float _tiempoAnillo = -1f;
        private bool _inicializada;

        public void Configurar(BarrierProfile perfil, Func<float> fraccionEnergia)
        {
            if (_inicializada || perfil == null || perfil.VisualMaterial == null)
                return;

            _perfil = perfil;
            _fraccionEnergia = fraccionEnergia;
            _inicializada = true;
            _animacion = new BarreraAnimada(
                perfil.DuracionDespliegue,
                perfil.DuracionGuardado,
                perfil.DuracionRuptura,
                perfil.UmbralParpadeo
            );
            _bloque = new MaterialPropertyBlock();
            _bloqueGrietas = new MaterialPropertyBlock();
            _bloqueAnillo = new MaterialPropertyBlock();

            _mesh = CrearMallaPanel();
            _panel = CrearRenderer(
                "Barrera frontal",
                transform,
                _mesh,
                perfil.VisualMaterial,
                out _renderer
            );
            _texturaGrietas = CrearTexturaGrietas();
            _materialGrietas = new Material(perfil.VisualMaterial)
            {
                renderQueue = perfil.VisualMaterial.renderQueue + 1,
            };
            _materialGrietas.SetTexture(RuidoId, _texturaGrietas);
            CrearRenderer("Grietas", _panel, _mesh, _materialGrietas, out _rendererGrietas);

            _meshAnillo = CrearMallaAnillo();
            _anillo = CrearRenderer(
                "Onda piso",
                transform,
                _meshAnillo,
                perfil.VisualMaterial,
                out _rendererAnillo
            );
            _anillo.localPosition = Vector3.up * AlturaAnillo;
            _anillo.gameObject.SetActive(false);

            _meshFragmento = CrearMallaFragmento();
            _contenedorFragmentos = new GameObject("Fragmentos barrera").transform;
            for (int i = 0; i < perfil.Fragmentos; i++)
            {
                var fragmento = CrearRenderer(
                    "Fragmento",
                    _contenedorFragmentos,
                    _meshFragmento,
                    perfil.VisualMaterial,
                    out var rendererFragmento
                );
                rendererFragmento.SetPropertyBlock(_bloque);
                fragmento.gameObject.SetActive(false);
                _fragmentos.Add(new Fragmento { Transform = fragmento });
            }

            _panel.gameObject.SetActive(false);
        }

        public void Mostrar(bool mostrar)
        {
            if (_animacion == null)
                return;
            if (mostrar)
            {
                _animacion.Activar();
                _ondas.Clear();
                _tiempoAnillo = 0f;
                _anillo.gameObject.SetActive(true);
            }
            else
            {
                _animacion.Desactivar();
            }
        }

        public void RegistrarGolpe(Vector3 origenMundo, float fraccionEnergia)
        {
            if (_animacion == null || !_animacion.Visible)
                return;
            _animacion.RegistrarGolpe(fraccionEnergia);
            Vector3 local = transform.InverseTransformPoint(origenMundo);
            float medioArco = MedioArco;
            _ondas.Add(
                new Onda
                {
                    Angulo = Mathf.Clamp(Mathf.Atan2(local.x, local.z), -medioArco, medioArco),
                    Altura = Mathf.Clamp01(
                        (local.y - _perfil.VisualBaseHeight) / _perfil.VisualHeight
                    ),
                    Tiempo = 0f,
                }
            );
        }

        public void Romper()
        {
            if (_animacion == null || !_animacion.Visible)
                return;
            _animacion.Romper();
            LanzarFragmentos();
        }

        private float MedioArco =>
            Mathf.Clamp(_perfil.FrontArcDegrees, 40f, 170f) * 0.5f * Mathf.Deg2Rad;

        private void Update()
        {
            if (_animacion == null)
                return;

            float dt = Time.deltaTime;
            float energia = _fraccionEnergia != null ? Mathf.Clamp01(_fraccionEnergia()) : 1f;
            _animacion.Tick(dt, energia);
            ActualizarAnillo(dt);
            ActualizarFragmentos(dt);

            bool panelVisible = _animacion.Visible && _animacion.Fase != FaseBarrera.Rompiendo;
            if (_panel.gameObject.activeSelf != panelVisible)
                _panel.gameObject.SetActive(panelVisible);
            if (!panelVisible)
                return;

            ActualizarMalla(dt);
            Color color = ColorPorEnergia(energia);
            float intensidad =
                (
                    _perfil.VisualIntensity
                    + Mathf.Sin(Time.time * _perfil.VisualPulseSpeed) * _perfil.VisualPulseAmplitude
                ) * FactorDeFase();
            if (_animacion.Parpadeando && Mathf.Sin(Time.time * _perfil.VelocidadParpadeo) < 0f)
                intensidad *= BrilloMinimoParpadeo;

            _bloque.SetColor(ColorId, color);
            _bloque.SetFloat(IntensidadId, intensidad);
            _bloque.SetFloat(DisolucionId, 0f);
            _renderer.SetPropertyBlock(_bloque);

            _bloqueGrietas.SetColor(ColorId, _perfil.ColorGrietas);
            _bloqueGrietas.SetFloat(IntensidadId, BrilloGrietas * FactorDeFase());
            _bloqueGrietas.SetFloat(
                DisolucionId,
                _animacion.Grietas <= 0f
                    ? DisolucionSinGrietas
                    : Mathf.Lerp(DisolucionSinGrietas, DisolucionGrietasMaximas, _animacion.Grietas)
            );
            _rendererGrietas.SetPropertyBlock(_bloqueGrietas);
        }

        private float FactorDeFase() =>
            _animacion.Fase == FaseBarrera.Guardando ? 1f - _animacion.Progreso : 1f;

        private float Despliegue()
        {
            float p = _animacion.Progreso;
            return _animacion.Fase switch
            {
                FaseBarrera.Desplegando => 1f - (1f - p) * (1f - p),
                FaseBarrera.Guardando => 1f - p * p,
                _ => 1f,
            };
        }

        private Color ColorPorEnergia(float energia)
        {
            if (energia >= _perfil.UmbralEnergiaMedia)
                return Color.Lerp(
                    _perfil.ColorEnergiaMedia,
                    _perfil.VisualColor,
                    Mathf.InverseLerp(_perfil.UmbralEnergiaMedia, 1f, energia)
                );
            if (energia >= _perfil.UmbralEnergiaBaja)
                return Color.Lerp(
                    _perfil.ColorEnergiaBaja,
                    _perfil.ColorEnergiaMedia,
                    Mathf.InverseLerp(
                        _perfil.UmbralEnergiaBaja,
                        _perfil.UmbralEnergiaMedia,
                        energia
                    )
                );
            return _perfil.ColorEnergiaBaja;
        }

        private void ActualizarMalla(float dt)
        {
            float despliegue = Despliegue();
            float medioArco = MedioArco * despliegue;
            float altura =
                _perfil.VisualHeight * Mathf.Lerp(AlturaInicialDespliegue, 1f, despliegue);
            bool desplegando = _animacion.Fase == FaseBarrera.Desplegando;

            for (int i = _ondas.Count - 1; i >= 0; i--)
            {
                _ondas[i].Tiempo += dt;
                if (_ondas[i].Tiempo >= _perfil.DuracionOndaImpacto)
                    _ondas.RemoveAt(i);
            }

            for (int c = 0; c <= Columnas; c++)
            {
                float t = (float)c / Columnas;
                float angulo = Mathf.Lerp(-medioArco, medioArco, t);
                float x = Mathf.Sin(angulo) * _perfil.VisualRadius;
                float z =
                    _perfil.VisualForwardOffset + _perfil.VisualCurveDepth * Mathf.Cos(angulo);
                float borde = desplegando
                    ? Mathf.Clamp01(1f - Mathf.Min(t, 1f - t) / AnchoBordeDespliegue)
                        * _perfil.BrilloBordeDespliegue
                    : 0f;
                for (int f = 0; f <= Filas; f++)
                {
                    float v = (float)f / Filas;
                    int indice = c * (Filas + 1) + f;
                    _vertices[indice] = new Vector3(x, _perfil.VisualBaseHeight + altura * v, z);
                    float brillo = BrilloBase + borde + BrilloDeOndas(angulo, v);
                    _colores[indice] = new Color(brillo, brillo, brillo, 1f);
                }
            }

            _mesh.SetVertices(_vertices);
            _mesh.SetColors(_colores);
            _mesh.RecalculateBounds();
        }

        private float BrilloDeOndas(float angulo, float altura)
        {
            float brillo = 0f;
            foreach (var onda in _ondas)
            {
                float progreso = onda.Tiempo / _perfil.DuracionOndaImpacto;
                float dx = (angulo - onda.Angulo) * _perfil.VisualRadius;
                float dy = (altura - onda.Altura) * _perfil.VisualHeight;
                float distancia = Mathf.Sqrt(dx * dx + dy * dy);
                float frente =
                    (distancia - _perfil.RadioOndaImpacto * progreso) / _perfil.AnchoOndaImpacto;
                brillo += Mathf.Exp(-frente * frente) * (1f - progreso) * BrilloOnda;
            }
            return brillo;
        }

        private void ActualizarAnillo(float dt)
        {
            if (_tiempoAnillo < 0f)
                return;
            _tiempoAnillo += dt;
            float progreso = Mathf.Clamp01(_tiempoAnillo / _perfil.DuracionOndaPiso);
            float avance = 1f - (1f - progreso) * (1f - progreso);
            _anillo.localScale =
                Vector3.one * Mathf.Lerp(EscalaInicialAnillo, _perfil.RadioOndaPiso, avance);
            _bloqueAnillo.SetColor(ColorId, _perfil.VisualColor);
            _bloqueAnillo.SetFloat(IntensidadId, _perfil.BrilloBordeDespliegue * (1f - progreso));
            _bloqueAnillo.SetFloat(DisolucionId, 0f);
            _rendererAnillo.SetPropertyBlock(_bloqueAnillo);
            if (progreso < 1f)
                return;
            _tiempoAnillo = -1f;
            _anillo.gameObject.SetActive(false);
        }

        private void LanzarFragmentos()
        {
            var aleatorio = new System.Random();
            float medioArco = MedioArco;
            foreach (var fragmento in _fragmentos)
            {
                float t = (float)aleatorio.NextDouble();
                float v = (float)aleatorio.NextDouble();
                float angulo = Mathf.Lerp(-medioArco, medioArco, t);
                Vector3 local = new Vector3(
                    Mathf.Sin(angulo) * _perfil.VisualRadius,
                    _perfil.VisualBaseHeight + _perfil.VisualHeight * v,
                    _perfil.VisualForwardOffset + _perfil.VisualCurveDepth * Mathf.Cos(angulo)
                );
                Vector3 hacia = transform.TransformDirection(
                    new Vector3(Mathf.Sin(angulo), 0.4f, Mathf.Cos(angulo))
                );
                fragmento.Transform.SetPositionAndRotation(
                    transform.TransformPoint(local),
                    Quaternion.LookRotation(hacia)
                        * Quaternion.Euler(0f, 0f, (float)aleatorio.NextDouble() * 360f)
                );
                fragmento.Escala = 1f;
                fragmento.Velocidad =
                    hacia * (_perfil.VelocidadFragmentos * (0.5f + (float)aleatorio.NextDouble()));
                fragmento.Giro =
                    new Vector3(
                        (float)aleatorio.NextDouble() - 0.5f,
                        (float)aleatorio.NextDouble() - 0.5f,
                        (float)aleatorio.NextDouble() - 0.5f
                    ) * GiroFragmentos;
                fragmento.Transform.gameObject.SetActive(true);
            }
        }

        private void ActualizarFragmentos(float dt)
        {
            if (_animacion.Fase != FaseBarrera.Rompiendo)
            {
                foreach (var fragmento in _fragmentos)
                    if (fragmento.Transform.gameObject.activeSelf)
                        fragmento.Transform.gameObject.SetActive(false);
                return;
            }

            float progreso = _animacion.Progreso;
            _bloque.SetColor(ColorId, ColorPorEnergia(0f));
            _bloque.SetFloat(IntensidadId, Mathf.Lerp(DestelloRuptura, 0f, progreso));
            _bloque.SetFloat(DisolucionId, 0f);
            foreach (var fragmento in _fragmentos)
            {
                fragmento.Velocidad += Vector3.down * GravedadFragmentos * dt;
                fragmento.Transform.position += fragmento.Velocidad * dt;
                fragmento.Transform.Rotate(fragmento.Giro * dt, Space.Self);
                fragmento.Transform.localScale = Vector3.one * (1f - progreso);
                fragmento.Transform.GetComponent<MeshRenderer>().SetPropertyBlock(_bloque);
            }
        }

        private static Transform CrearRenderer(
            string nombre,
            Transform padre,
            Mesh mesh,
            Material material,
            out MeshRenderer renderer
        )
        {
            var objeto = new GameObject(nombre);
            objeto.transform.SetParent(padre, false);
            objeto.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = objeto.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return objeto.transform;
        }

        private Mesh CrearMallaPanel()
        {
            int total = (Columnas + 1) * (Filas + 1);
            _vertices = new Vector3[total];
            _colores = new Color[total];
            var uv = new Vector2[total];
            var triangulos = new List<int>(Columnas * Filas * 12);
            for (int c = 0; c <= Columnas; c++)
            for (int f = 0; f <= Filas; f++)
                uv[c * (Filas + 1) + f] = new Vector2((float)c / Columnas, (float)f / Filas);

            for (int c = 0; c < Columnas; c++)
            for (int f = 0; f < Filas; f++)
            {
                int a = c * (Filas + 1) + f;
                int b = a + 1;
                int d = a + Filas + 1;
                int e = d + 1;
                triangulos.AddRange(new[] { a, b, d, b, e, d, d, b, a, d, e, b });
            }

            var mesh = new Mesh { name = "Malla barrera curva Zendre" };
            mesh.MarkDynamic();
            mesh.vertices = _vertices;
            mesh.colors = _colores;
            mesh.uv = uv;
            mesh.SetTriangles(triangulos, 0);
            return mesh;
        }

        private static Mesh CrearMallaAnillo()
        {
            var vertices = new Vector3[(SegmentosAnillo + 1) * 2];
            var uv = new Vector2[vertices.Length];
            var colores = new Color[vertices.Length];
            var triangulos = new List<int>(SegmentosAnillo * 12);
            for (int i = 0; i <= SegmentosAnillo; i++)
            {
                float angulo = i * Mathf.PI * 2f / SegmentosAnillo;
                var direccion = new Vector3(Mathf.Cos(angulo), 0f, Mathf.Sin(angulo));
                vertices[i * 2] = direccion * RadioInteriorAnillo;
                vertices[i * 2 + 1] = direccion;
                uv[i * 2] = new Vector2((float)i / SegmentosAnillo, 0f);
                uv[i * 2 + 1] = new Vector2((float)i / SegmentosAnillo, 1f);
                colores[i * 2] = Color.clear;
                colores[i * 2 + 1] = Color.white;
                if (i == SegmentosAnillo)
                    continue;
                int v = i * 2;
                triangulos.AddRange(
                    new[]
                    {
                        v,
                        v + 1,
                        v + 2,
                        v + 1,
                        v + 3,
                        v + 2,
                        v + 2,
                        v + 1,
                        v,
                        v + 2,
                        v + 3,
                        v + 1,
                    }
                );
            }

            var mesh = new Mesh { name = "Onda piso barrera" };
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.colors = colores;
            mesh.SetTriangles(triangulos, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private Mesh CrearMallaFragmento()
        {
            float ancho = _perfil.VisualRadius / 3f;
            float alto = _perfil.VisualHeight / 4f;
            var mesh = new Mesh { name = "Fragmento barrera" };
            mesh.vertices = new[]
            {
                new Vector3(-ancho * 0.5f, -alto * 0.4f, 0f),
                new Vector3(ancho * 0.6f, -alto * 0.5f, 0f),
                new Vector3(ancho * 0.1f, alto * 0.55f, 0f),
            };
            mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up };
            mesh.colors = new[] { Color.white, Color.white, Color.white };
            mesh.triangles = new[] { 0, 1, 2, 2, 1, 0 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Texture2D CrearTexturaGrietas()
        {
            var valores = new float[TamanoTexturaGrietas * TamanoTexturaGrietas];
            var aleatorio = new System.Random(SemillaGrietas);
            void Trazar(Vector2 inicio, float direccion, float largo, float valor, int nivel)
            {
                Vector2 punto = inicio;
                for (int paso = 0; paso < largo; paso++)
                {
                    direccion += ((float)aleatorio.NextDouble() - 0.5f) * 0.5f;
                    punto += new Vector2(Mathf.Cos(direccion), Mathf.Sin(direccion));
                    int x = Mathf.FloorToInt(punto.x);
                    int y = Mathf.FloorToInt(punto.y);
                    if (
                        x < 1
                        || y < 1
                        || x >= TamanoTexturaGrietas - 1
                        || y >= TamanoTexturaGrietas - 1
                    )
                        return;
                    int indice = y * TamanoTexturaGrietas + x;
                    valores[indice] = Mathf.Max(valores[indice], valor);
                    if (nivel < 3 && aleatorio.NextDouble() < 0.025)
                        Trazar(
                            punto,
                            direccion + ((float)aleatorio.NextDouble() - 0.5f) * 2f,
                            largo * 0.45f,
                            valor - 0.25f,
                            nivel + 1
                        );
                }
            }

            var centro = new Vector2(TamanoTexturaGrietas * 0.5f, TamanoTexturaGrietas * 0.45f);
            for (int i = 0; i < 7; i++)
                Trazar(
                    centro,
                    i * Mathf.PI * 2f / 7f + (float)aleatorio.NextDouble(),
                    TamanoTexturaGrietas * 0.6f,
                    0.95f,
                    0
                );

            var textura = new Texture2D(
                TamanoTexturaGrietas,
                TamanoTexturaGrietas,
                TextureFormat.R8,
                false,
                true
            )
            {
                name = "Grietas barrera",
                wrapMode = TextureWrapMode.Clamp,
            };
            var pixeles = new Color[valores.Length];
            for (int i = 0; i < valores.Length; i++)
                pixeles[i] = new Color(valores[i], valores[i], valores[i], 1f);
            textura.SetPixels(pixeles);
            textura.Apply(false, true);
            return textura;
        }

        private void OnDestroy()
        {
            if (_mesh != null)
                Destroy(_mesh);
            if (_meshAnillo != null)
                Destroy(_meshAnillo);
            if (_meshFragmento != null)
                Destroy(_meshFragmento);
            if (_materialGrietas != null)
                Destroy(_materialGrietas);
            if (_texturaGrietas != null)
                Destroy(_texturaGrietas);
            if (_contenedorFragmentos != null)
                Destroy(_contenedorFragmentos.gameObject);
        }
    }
}
