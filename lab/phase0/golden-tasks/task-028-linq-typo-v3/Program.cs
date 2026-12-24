using System;
using System.Threading.Tasks;
using System.Linq;
var numbers3 = new[] { 3, 1, 2 };
Console.WriteLine(numbers3.Orderby(x => x).First());
