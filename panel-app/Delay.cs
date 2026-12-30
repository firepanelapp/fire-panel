// Internet delay: one small ping every two seconds, on its own thread, so a slow answer never holds anything up.
// While a game talks to a server, that server gets the same small ping too, and its answer is shown instead ("PING" in place of "LAT").
// Many game servers do not answer pings. Then the ordinary delay stays, and the server is asked again only once a minute.
// Shows the middle value of the last five answers. No answer from anywhere for a while shows "--".
using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading;

namespace PanelApp
{
    public sealed class Delay : IDisposable
    {
        sealed class Row
        {
            readonly Queue<double> last = new Queue<double>(); public int Missed;
            public void Take(double? ms) { if (ms.HasValue) { Missed = 0; last.Enqueue(ms.Value); if (last.Count > 5) last.Dequeue(); } else if (++Missed >= 3) last.Clear(); }
            public double? Middle { get { if (last.Count == 0) return null; var a = last.ToArray(); Array.Sort(a); return a[a.Length / 2]; } }
        }
        readonly string host; readonly Thread thread; readonly ManualResetEvent stop = new ManualResetEvent(false); readonly object gate = new object();
        Row home = new Row(), away = new Row(); uint game; int rest;
        public Delay(string host) { this.host = host; thread = new Thread(Work) { IsBackground = true, Name = "ping" }; thread.Start(); }

        void Work()
        {
            var data = new byte[16];
            using (var ping = new Ping())
                do
                {
                    Take(Ask(ping, host, data)); uint g = GameTurn(); if (g != 0) TakeGame(g, Ask(ping, Address(g).ToString(), data));
                } while (!stop.WaitOne(2000));
        }
        static double? Ask(Ping ping, string to, byte[] data) { try { var r = ping.Send(to, 1000, data); if (r.Status == IPStatus.Success) return Math.Max(1, r.RoundtripTime); } catch (Exception) { } return null; }
        public static IPAddress Address(uint a) { return new IPAddress(new[] { (byte)(a >> 24), (byte)(a >> 16), (byte)(a >> 8), (byte)a }); }

        // The server of the game in front, 0 for none.
        public uint Game { set { lock (gate) if (value != game) { game = value; away = new Row(); rest = 0; } } }
        // Whom to ask this turn: the game's server, or 0 while it is left alone because it does not answer.
        public uint GameTurn() { lock (gate) { if (game == 0) return 0; if (rest > 0) { rest--; return 0; } return game; } }
        public void TakeGame(uint server, double? ms) { lock (gate) { if (server != game) return; away.Take(ms); if (away.Missed >= 3) { away.Missed = 2; rest = 30; } } }
        public void Take(double? ms) { lock (gate) home.Take(ms); }
        public double? GameDelay { get { lock (gate) return game == 0 ? null : away.Middle; } }
        public double? Latest { get { lock (gate) return home.Middle; } }
        public void Dispose() { stop.Set(); }
    }
}