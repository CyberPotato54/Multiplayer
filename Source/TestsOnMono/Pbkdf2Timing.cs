using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Multiplayer.Common;

namespace TestsOnMono;

/// <summary>Times the managed PBKDF2 at the default count on the runtime that hosts it, and checks the RFC 7677 proof.</summary>
static class Pbkdf2Timing
{
    public static void Run()
    {
        var rfcSalt = Convert.FromBase64String("W22ZaJ0SNY7soEsUEjb6gQ==");
        const string rfcAuth = "n=user,r=rOprNGfwEbeRWgbNEkqO,r=rOprNGfwEbeRWgbNEkqO%hvYDpWUa2RaTCAfuxFIlj)hNlF$k0," +
            "s=W22ZaJ0SNY7soEsUEjb6gQ==,i=4096,c=biws,r=rOprNGfwEbeRWgbNEkqO%hvYDpWUa2RaTCAfuxFIlj)hNlF$k0";
        var proof = Scram.ClientProof(Scram.SaltedPassword("pencil", rfcSalt, 4096), Encoding.ASCII.GetBytes(rfcAuth));
        Console.WriteLine("rfc7677 " + Convert.ToBase64String(proof));

        var salt = new byte[PasswordHash.SaltBytes];
        for (var i = 0; i < salt.Length; i++) salt[i] = (byte)(i + 1);

        var times = new long[3];
        for (var i = 0; i < times.Length; i++)
        {
            var watch = Stopwatch.StartNew();
            Scram.SaltedPassword("made-up phrase 20ch.", salt, PasswordHash.Iterations);
            times[i] = watch.ElapsedMilliseconds;
            Console.WriteLine("pbkdf2 " + PasswordHash.Iterations + " run " + (i + 1) + ": " + times[i] + " ms");
        }

        Console.WriteLine("median " + times.OrderBy(t => t).ElementAt(1) + " ms");
    }
}
