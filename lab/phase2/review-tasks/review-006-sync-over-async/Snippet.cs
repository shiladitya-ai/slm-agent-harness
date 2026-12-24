using System.Threading.Tasks;
class Loader { public string Load() { return FetchAsync().Result; } private async Task<string> FetchAsync() { await Task.Delay(10); return "data"; } }
