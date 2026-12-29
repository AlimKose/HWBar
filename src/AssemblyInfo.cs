// Surum kimligi. Buraya kadar hicbir yerde yoktu: exe'nin surum alani bos oldugu icin
// "kullanicida hangi yapi var" sorusu cevaplanamiyordu (2026-08-09 olcumu: grep bos).
//
// AppxManifest.xml icindeki Identity/@Version ile ELDE esitlenir. Store guncellemesi
// artan surum ister; ikisi ayrisirsa magazadaki paket ile ikilinin surumu celisir.

using System.Reflection;
using System.Runtime.InteropServices;

[assembly: AssemblyTitle("HWBar")]
[assembly: AssemblyDescription("Tiny always-on-top hardware bar: CPU, GPU, RAM.")]
[assembly: AssemblyProduct("HWBar")]
// Store'daki yayimci adi (AppxManifest > PublisherDisplayName) ile ayni olmali.
[assembly: AssemblyCompany("AlimKose")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Alim Kose. MIT.")]

[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

[assembly: ComVisible(false)]
