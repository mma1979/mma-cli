using Mma.Cli.Shared.Reporting;

namespace Mma.Cli.Shared.Helpers
{
    public enum OutputClass : int
    {
        Defaut = 0,
        Success,
        Warning,
        Error
    }

    public class Output
    {
        public static void PrintF(OutputClass cls, string msg)
        {
            _ = cls switch
            {
                OutputClass.Success => Success(msg),
                OutputClass.Warning => Warning(msg),
                OutputClass.Error => Error(msg),
                _ => Default(msg)
            };
        }

        public static string Default(string msg)
        {
            if (!CliOutputContext.IsJsonMode)
            {
                Console.WriteLine(msg);
            }

            return "Default";
        }

        public static string Success(string msg)
        {
            if (!CliOutputContext.IsJsonMode)
            {
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine(msg);
                Console.ResetColor();
            }

            return "Success";
        }

        public static string Warning(string msg)
        {
            if (CliOutputContext.IsJsonMode)
            {
                CliOutputContext.RecordWarning(msg);
            }
            else
            {
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine(msg);
                Console.ResetColor();
            }

            return "Warning";
        }

        public static string Error(string msg)
        {
            if (!CliOutputContext.IsJsonMode)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine(msg);
                Console.ResetColor();
            }

            return "Error";
        }

        public static Task Error(string msg, CancellationToken _)
        {
            Error(msg);
            return Task.CompletedTask;
        }
    }
}
