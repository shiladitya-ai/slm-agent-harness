using System;
using System.Threading.Tasks;
async Task<int> Compute2() { await Task.Delay(1); return 2; }
int value2 = Compute2();
Console.WriteLine(value2);
