using System;
using System.Threading.Tasks;
Console.WriteLine(new Greeter3().Greet());
interface IGreeter3 { string Greet(); }
class Greeter3 : IGreeter3 { }
