using System;
using System.Threading.Tasks;
Console.WriteLine(new Greeter1().Greet());
interface IGreeter1 { string Greet(); }
class Greeter1 : IGreeter1 { }
