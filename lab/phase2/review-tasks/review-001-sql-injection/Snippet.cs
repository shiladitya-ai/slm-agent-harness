using System.Data.SqlClient;
class Repo { public void Find(string name) { var cmd = new SqlCommand($"SELECT * FROM Users WHERE Name = '{name}'"); cmd.ExecuteReader(); } }
