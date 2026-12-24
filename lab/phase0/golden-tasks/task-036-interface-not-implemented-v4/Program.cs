using System;
using System.Threading.Tasks;
Console.WriteLine(new Greeter4().Greet());
interface IGreeter4 { string Greet(); }
class Greeter4 : IGreeter4 { }
