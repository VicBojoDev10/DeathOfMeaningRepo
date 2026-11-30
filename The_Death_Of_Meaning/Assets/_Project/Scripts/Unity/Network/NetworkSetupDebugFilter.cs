using UnityEngine;

namespace TDOM.Unity
{
    /// <summary>Oculta logs y warnings rutinarios mientras está cargada NetworkSetup.</summary>
    public sealed class NetworkSetupDebugFilter : MonoBehaviour
    {
        private static int _instanciasActivas;
        private static LogType _filtroAnterior;

        private void Awake()
        {
            if (_instanciasActivas++ == 0)
                _filtroAnterior = Debug.unityLogger.filterLogType;

            Debug.unityLogger.filterLogType = LogType.Error;
        }

        private void OnDestroy()
        {
            _instanciasActivas = Mathf.Max(0, _instanciasActivas - 1);
            if (_instanciasActivas == 0)
                Debug.unityLogger.filterLogType = _filtroAnterior;
        }
    }
}
