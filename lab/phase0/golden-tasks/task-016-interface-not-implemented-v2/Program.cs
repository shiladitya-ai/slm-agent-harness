using System;
using System.Threading.Tasks;
Console.WriteLine(new Greeter2().Greet());
interface IGreeter2 { string Greet(); }
class Greeter2 : IGreeter2 { }
