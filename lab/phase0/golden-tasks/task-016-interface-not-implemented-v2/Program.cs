using System;
using System.Threading.Tasks;
interface IGreeter2 { string Greet(); }
class Greeter2 : IGreeter2 { }
Console.WriteLine(new Greeter2().Greet());
