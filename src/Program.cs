using System;
using System.Threading;
using System.Windows.Forms;

namespace SmartAutoRotate
{
    internal static class Program
    {
        private const string MutexName = @"Local\SmartAutoRotate_SingleInstance_Mutex";
        private const string ShowEventName = @"Local\SmartAutoRotate_ShowWindow_Event";

        [STAThread]
        private static void Main(string[] args)
        {
            bool createdNew;
            using (Mutex instanceMutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        using (EventWaitHandle showEvt = EventWaitHandle.OpenExisting(ShowEventName))
                        {
                            showEvt.Set();
                        }
                    }
                    catch
                    {
                    }
                    return;
                }

                bool startMinimized = false;
                if (args != null)
                {
                    for (int i = 0; i < args.Length; i++)
                    {
                        if (string.Equals(args[i], "--minimized", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(args[i], "/minimized", StringComparison.OrdinalIgnoreCase))
                        {
                            startMinimized = true;
                        }
                    }
                }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    LogCrash("ThreadException", e.Exception);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
                {
                    LogCrash("UnhandledException", e.ExceptionObject as Exception);
                };

                TrayApplicationContext ctx = new TrayApplicationContext(startMinimized);

                // Listen for second-instance activation requests to surface the monitor window
                EventWaitHandle activateEvt = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
                RegisteredWaitHandle waitReg = ThreadPool.RegisterWaitForSingleObject(
                    activateEvt,
                    delegate
                    {
                        try
                        {
                            ctx.RequestShowMonitorFromThread();
                        }
                        catch (Exception ex) { LogCrash("ActivateEvent", ex); }
                    },
                    null,
                    -1,
                    false);

                try
                {
                    Application.Run(ctx);
                }
                catch (Exception ex)
                {
                    LogCrash("ApplicationRun", ex);
                }
                finally
                {
                    waitReg.Unregister(activateEvt);
                    activateEvt.Dispose();
                }
            }
        }

        private static void LogCrash(string source, Exception ex)
        {
            try
            {
                string dir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "SmartAutoRotate");
                if (!System.IO.Directory.Exists(dir)) System.IO.Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, "error.log");
                string msg = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] [{1}] {2}{3}",
                    DateTime.Now, source, ex != null ? ex.ToString() : "(null)", Environment.NewLine);
                System.IO.File.AppendAllText(path, msg);
            }
            catch { }
        }
    }
}
