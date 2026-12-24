using System;
using System.Threading.Tasks;
async Task<int> Compute3() { await Task.Delay(1); return 3; }
int value3 = Compute3();
Console.WriteLine(value3);
