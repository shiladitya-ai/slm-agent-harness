using System;
using System.Threading.Tasks;
interface IGreeter1 { string Greet(); }
class Greeter1 : IGreeter1 { }
Console.WriteLine(new Greeter1().Greet());
