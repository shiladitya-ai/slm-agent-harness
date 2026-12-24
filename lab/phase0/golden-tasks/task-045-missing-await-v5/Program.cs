using System;
using System.Threading.Tasks;
async Task<int> Compute5() { await Task.Delay(1); return 5; }
int value5 = Compute5();
Console.WriteLine(value5);
