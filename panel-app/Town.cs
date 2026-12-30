// The weather part of the remote: where the weather is for, a city search, and the way back to "where this PC is".
// The place is kept in its own file, not in the look, so a look can be given to others without telling them where you live.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace PanelApp
{
    sealed partial class RemoteForm
    {
        List<Spot> towns; string townNote, typed = "", skyLast; Label skyNote; public static Func<string, string> Lookup = Weather.Get;
        string PlaceFile { get { return Path.Combine(lookHome, Places.FileName); } }
        string SkyText { get { return townNote ?? (newPlace == Places.Off ? "No weather. Press Apply to switch it off." : newPlace != null ? (newPlace == Places.Auto ? "This PC's location." : newPlace.Substring(newPlace.IndexOf((char)124) + 1) + ".") + " Press Apply to use it." : string.IsNullOrEmpty(skyLast) ? "Looking up the weather..." : skyLast); } }

        void WeatherPart()
        {
            Head("Weather", "By default the weather is for where this PC is. You can also pick a city."); skyNote = Add(new Label { Text = SkyText, ForeColor = Text1, Name = "skynote" }, 12, 362, 42); at += 46;
            bool sky = (newPlace ?? PlaceNow()) != Places.Off; var net = Add(new Flip { Text = "Weather from the internet", On = sky, Name = "skyon" }, 14, 360, 30); at += 34; net.Changed += delegate { if (!net.On) SetPlace(Places.Off); else if (PlaceNow() == Places.Off) SetPlace(Places.Auto); else SetPlace(PlaceNow()); }; if (!sky) { Note("Nothing is asked for, and the box shows the date instead."); return; }
            Add(new Label { Text = "Type a city", ForeColor = Text1 }, 12, 200, 20); at += 22; var box = Add(new TextBox { Text = typed, MaxLength = 60, BackColor = Skin.Field, ForeColor = Text1, BorderStyle = BorderStyle.FixedSingle, Name = "city", AccessibleName = "City" }, 14, 216, 34);
            box.TextChanged += delegate { typed = box.Text; }; box.KeyDown += (o, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; FindTown(); } }; Button("Find city", 240, 134, FindTown); at += 40;            if (towns != null && towns.Count > 0) { var items = new List<object> { "Pick your city" }; items.AddRange(towns.Cast<object>()); Choice(null, items, 0, i => { if (i > 0) SetPlace(towns[i - 1].Text); }).Name = "towns"; at += 4; }
            Button("Use this PC's location", 14, 360, delegate { SetPlace(Places.Auto); }); at += 40; Note("Weather by Open-Meteo.com, in the US also by the National Weather Service. Cities by GeoNames.");
        }
        // Called once a second with what the weather itself says about its place.
        void SkySays(string note) { if (note != null) skyLast = note; if (editing && tab == 7 && skyNote != null && !skyNote.IsDisposed && skyNote.Text != SkyText) skyNote.Text = SkyText; }

        string PlaceNow() { try { return File.Exists(PlaceFile) ? File.ReadAllText(PlaceFile).Trim() : null; } catch (Exception) { return null; } }
        void SetPlace(string text) { Remember(); string has = PlaceNow(); newPlace = has == text ? null : text; towns = null; typed = ""; townNote = null; Status(); Later(); }
        void FindTown()
        {
            string t = typed.Trim(); if (t.Length < 2) { townNote = "Type the name of your city first."; Later(); return; } townNote = "Searching..."; if (skyNote != null) skyNote.Text = townNote;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<Spot> l = null; try { l = Places.Found(Lookup(Places.Url(t))); } catch (Exception) { }
                try { BeginInvoke(new Action(delegate { towns = l; townNote = l == null ? "The search did not answer. Check the internet connection and try again." : l.Count == 0 ? "No city found with that name. Try the nearest bigger one." : l.Count == 1 ? "Found one. Pick it below." : "Found " + l.Count + ". Pick yours below."; Rebuild(); })); } catch (Exception) { }
            });
        }
    }
}
