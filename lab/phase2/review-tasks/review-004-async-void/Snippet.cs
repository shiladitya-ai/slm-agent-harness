using System.Threading.Tasks;
class Worker { public async void Run() { await Task.Delay(100); throw new System.Exception("boom"); } }
