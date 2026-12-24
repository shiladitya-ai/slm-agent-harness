using System;
using System.Threading.Tasks;
interface IGreeter5 { string Greet(); }
class Greeter5 : IGreeter5 { }
Console.WriteLine(new Greeter5().Greet());
