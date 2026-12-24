using System;
using System.Threading.Tasks;
using System.Linq;
var numbers5 = new[] { 3, 1, 2 };
Console.WriteLine(numbers5.Orderby(x => x).First());
