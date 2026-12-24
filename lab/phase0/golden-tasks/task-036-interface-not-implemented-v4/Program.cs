using System;
using System.Threading.Tasks;
interface IGreeter4 { string Greet(); }
class Greeter4 : IGreeter4 { }
Console.WriteLine(new Greeter4().Greet());
