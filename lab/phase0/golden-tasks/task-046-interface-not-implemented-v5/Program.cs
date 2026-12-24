using System;
using System.Threading.Tasks;
Console.WriteLine(new Greeter5().Greet());
interface IGreeter5 { string Greet(); }
class Greeter5 : IGreeter5 { }
