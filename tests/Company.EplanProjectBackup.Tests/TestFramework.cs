using System;
using System.Collections.Generic;
using System.Linq;

namespace Company.EplanProjectBackup.Tests
{
    internal sealed class TestRunner
    {
        private readonly List<string> _failures = new List<string>();
        private int _passed;

        public void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("PASS " + name);
            }
            catch (Exception exception)
            {
                _failures.Add(name + ": " + exception.Message);
                Console.WriteLine("FAIL " + name + " — " + exception.Message);
            }
        }

        public int Finish()
        {
            Console.WriteLine();
            Console.WriteLine("Passed: " + _passed + "; Failed: " + _failures.Count);
            foreach (var failure in _failures)
            {
                Console.WriteLine("  " + failure);
            }

            return _failures.Count == 0 ? 0 : 1;
        }
    }

    internal static class Assert
    {
        public static void True(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        public static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
            {
                throw new InvalidOperationException(message + " Expected: " + expected + "; actual: " + actual + ".");
            }
        }

        public static void SequenceEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual, string message)
        {
            if (!expected.SequenceEqual(actual))
            {
                throw new InvalidOperationException(message);
            }
        }

        public static void Contains(string expected, string actual, string message)
        {
            if (actual == null || actual.IndexOf(expected, StringComparison.Ordinal) < 0)
            {
                throw new InvalidOperationException(message + " Missing: " + expected);
            }
        }
    }
}
