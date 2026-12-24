using System;
using System.Threading.Tasks;
using System.Linq;
var numbers2 = new[] { 3, 1, 2 };
Console.WriteLine(numbers2.Orderby(x => x).First());
