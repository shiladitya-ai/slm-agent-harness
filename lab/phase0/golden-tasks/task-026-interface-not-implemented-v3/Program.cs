using System;
using System.Threading.Tasks;
interface IGreeter3 { string Greet(); }
class Greeter3 : IGreeter3 { }
Console.WriteLine(new Greeter3().Greet());
