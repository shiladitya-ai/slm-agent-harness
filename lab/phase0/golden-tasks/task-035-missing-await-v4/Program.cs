using System;
using System.Threading.Tasks;
async Task<int> Compute4() { await Task.Delay(1); return 4; }
int value4 = Compute4();
Console.WriteLine(value4);
