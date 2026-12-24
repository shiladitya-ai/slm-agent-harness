using System;
using System.Threading.Tasks;
async Task<int> Compute1() { await Task.Delay(1); return 1; }
int value1 = Compute1();
Console.WriteLine(value1);
