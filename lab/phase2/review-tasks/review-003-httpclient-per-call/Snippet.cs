using System.Net.Http;
using System.Threading.Tasks;
class Svc { public async Task<string> GetAsync(string url) { var client = new HttpClient(); return await client.GetStringAsync(url); } }
