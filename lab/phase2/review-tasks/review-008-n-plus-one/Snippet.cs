using System.Collections.Generic;
class Orders { public List<string> LoadAll(List<int> ids) { var r = new List<string>(); foreach (var id in ids) r.Add(QueryOne(id)); return r; } private string QueryOne(int id) => "row" + id; }
