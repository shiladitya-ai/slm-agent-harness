using System;
using System.Threading.Tasks;
T Max4<T>(T a, T b) where T : IComparable<T> => a.CompareTo(b) > 0 ? a : b;
Console.WriteLine(Max4(new object(), new object()));
