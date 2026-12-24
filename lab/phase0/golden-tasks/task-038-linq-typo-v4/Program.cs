using System;
using System.Threading.Tasks;
using System.Linq;
var numbers4 = new[] { 3, 1, 2 };
Console.WriteLine(numbers4.Orderby(x => x).First());
