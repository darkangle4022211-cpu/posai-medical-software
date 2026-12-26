using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace POSAI.Setup
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Application.ThreadException += (sender, e) =>
            {
                LogError(e.Exception);
                MessageBox.Show($"Installation Error:\n{e.Exception.Message}", "POSAI Setup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };

            AppDomain.CurrentDomain.UnhandledException += (sender, e) =>
            {
                var ex = e.ExceptionObject as Exception;
                if (ex != null) LogError(ex);
                MessageBox.Show($"Installation Critical Error:\n{ex?.Message}", "POSAI Setup Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };

            bool silent = args != null && args.Any(a => 
                a.Equals("/silent", StringComparison.OrdinalIgnoreCase) || 
                a.Equals("/update", StringComparison.OrdinalIgnoreCase) || 
                a.Equals("-silent", StringComparison.OrdinalIgnoreCase));

            string? targetDir = null;
            if (args != null)
            {
                foreach (var arg in args)
                {
                    if (arg.StartsWith("/dir=", StringComparison.OrdinalIgnoreCase))
                        targetDir = arg.Substring(5).Trim('"');
                    else if (arg.StartsWith("-dir=", StringComparison.OrdinalIgnoreCase))
                        targetDir = arg.Substring(5).Trim('"');
                }
            }

            Application.Run(new InstallerForm(silent, targetDir));
        }

        private static void LogError(Exception ex)
        {
            try
            {
                string logPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "POSAI_Setup_Error.log");
                File.AppendAllText(logPath, $"[{DateTime.Now}] {ex.Message}\n{ex.StackTrace}\n\n");
            }
            catch { }
        }
    }
}
