using System.IO;
class Reader { public string Read(string path) { var fs = new FileStream(path, FileMode.Open); var sr = new StreamReader(fs); return sr.ReadToEnd(); } }
