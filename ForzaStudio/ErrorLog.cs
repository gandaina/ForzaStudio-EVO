namespace ForzaStudio
{
    using System;
    using System.IO;

    // Errors the program goes on from without a message: what happened and where, in errors.log beside the exe.
    //   yyyy-MM-dd HH:mm:ss [viewport] <what>, then the exception with its stack
    internal static class ErrorLog
    {
        private static readonly object gate = new object();

        public static void Write(string where, string what, Exception e)
        {
            try
            {
                lock (gate)
                {
                    string file = Path.Combine(System.Windows.Forms.Application.StartupPath, "errors.log");
                    if (File.Exists(file) && new FileInfo(file).Length > 1 << 20)
                    {
                        File.Delete(file);
                    }
                    File.AppendAllText(file, string.Format("{0:yyyy-MM-dd HH:mm:ss} [{1}] {2}\r\n{3}\r\n", DateTime.Now, where, what, e));
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
