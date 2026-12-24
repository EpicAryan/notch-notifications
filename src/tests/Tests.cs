using System;
using System.Collections.Generic;
using System.Linq;

namespace SessionNotifier
{
    /// A small test program: each test is a sentence and a check. No test framework needed.
    static partial class Tests
    {
        static int passed, failed;
        static string only = "";  // tests.exe --window "some words" runs only the tests with these words in their name

        [STAThread]
        static int Main(string[] args)
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);  // or a failure may be unreadable
            if (args.Length == 2 && args[0] == "--pictures") { Pictures(args[1]); return 0; }
            if (args.Length == 2) only = args[1];
            if (args.Contains("--window")) WindowTests();
            else if (args.Contains("--helper")) EndToEndTests();
            else
            {
                SessionTests();
                PlaceTests();
                TextTests();
                PainterTests();
                MessageTests();
                NotchTests();
                StartupTests();
            }
            Console.WriteLine(failed == 0 ? "All " + passed + " tests passed." : failed + " of " + (passed + failed) + " tests FAILED.");
            return failed == 0 ? 0 : 1;
        }

        static void Test(string name, Action body)
        {
            if (!name.Contains(only)) return;
            try { body(); passed++; }
            catch (Exception e)
            {
                failed++;
                Console.WriteLine("FAIL  " + name);
                Console.WriteLine("      " + (e is CheckFailed ? e.Message : e.ToString()));
            }
        }

        sealed class CheckFailed : Exception { public CheckFailed(string message) : base(message) { } }

        static void Equal(object expected, object actual, string what = "")
        {
            if (!object.Equals(expected, actual))
                throw new CheckFailed(what + " expected <" + (expected ?? "null") + "> but got <" + (actual ?? "null") + ">");
        }

        static void True(bool condition, string what) { if (!condition) throw new CheckFailed(what); }
    }
}
