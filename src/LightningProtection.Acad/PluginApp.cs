using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Runtime;
using LightningProtection.Acad.UI;

[assembly: ExtensionApplication(typeof(LightningProtection.Acad.PluginApp))]
[assembly: CommandClass(typeof(LightningProtection.Acad.Commands))]

namespace LightningProtection.Acad
{
    public sealed class PluginApp : IExtensionApplication
    {
        /// <summary>
        /// Исключение из Initialize AutoCAD считает ошибкой загрузки и не регистрирует команды,
        /// поэтому лента подключается с перехватом ошибок.
        /// </summary>
        public void Initialize()
        {
            var ed = Application.DocumentManager.MdiActiveDocument?.Editor;
            ed?.WriteMessage("\nМолниезащита загружена: вкладка «Молниезащита» на ленте, команды LPROT, LPROTDRAW, LPROTREPORT, LPROTCLEAR.\n");

            try
            {
                RibbonBuilder.Initialize();
            }
            catch (System.Exception ex)
            {
                ed?.WriteMessage($"Вкладка на ленте не создана: {ex.Message}\n");
            }
        }

        public void Terminate()
        {
        }
    }
}
