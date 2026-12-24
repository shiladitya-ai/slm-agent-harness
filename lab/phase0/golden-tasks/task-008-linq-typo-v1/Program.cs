using System;
using System.Threading.Tasks;
using System.Linq;
var numbers1 = new[] { 3, 1, 2 };
Console.WriteLine(numbers1.Orderby(x => x).First());
