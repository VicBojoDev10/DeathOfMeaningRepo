using TDOM.Unity.UI;
using UnityEngine.SceneManagement;

namespace TDOM.Unity
{
    public static class RegresoMenuPrincipal
    {
        private const string EscenaMenuPrincipal = "MainMenu";

        public static void CerrarVentanasDePartida()
        {
            var ui = UiManager.Instance;
            ui?.CloseWindow(WindowsIds.PausaUI);
            ui?.CloseWindow(WindowsIds.RetryPopUpUI);
            ui?.CloseWindow(WindowsIds.ExitPopUpUI);
            ui?.CloseGameplayWindow();
            ui?.CloseWindow(WindowsIds.VictoriaUI);
            ui?.CloseWindow(WindowsIds.DerrotaUI);

            GlobalGameManager.Instance?.DetenerMusicaPartida();
            GlobalGameManager.Instance?.ReproducirMusicaMenu();
        }

        public static void CargarMenu()
        {
            var ui = UiManager.Instance;
            if (ui == null)
            {
                SceneManager.LoadScene(EscenaMenuPrincipal);
                return;
            }

            ui.LoadScene(
                EscenaMenuPrincipal,
                onSceneLoaded: () =>
                {
                    ui.CloseWindow(WindowsIds.ConnectionMenuUI);
                    ui.CloseWindow(WindowsIds.ChSelectionUI);
                    ui.ShowWindow(WindowsIds.MainMenuUI);
                    (ui.GetWindow(WindowsIds.MainMenuUI) as MainMenuUI)?.FocusFirstElement();
                }
            );
        }

        public static void Ejecutar()
        {
            CerrarVentanasDePartida();
            CargarMenu();
        }
    }
}
