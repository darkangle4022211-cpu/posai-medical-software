using System;
using System.Windows.Forms;

namespace POSAI.Online.Setup
{
    internal static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            ApplicationConfiguration.Initialize();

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
    }
}
