// File: Program.cs
using System;
using System.Windows.Forms;
using Cassandra;

namespace QuanLyBaoHanhSanPham
{
    internal static class Program
    {
        public static Cluster DbCluster;
        public static ISession DbSession;

        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            try
            {
                // Kết nối keyspace có sẵn: warrantymanagement
                DbCluster = Cluster.Builder()
                                   .AddContactPoint("127.0.0.1")
                                   .WithPort(9042)
                                   .Build();
                DbSession = DbCluster.Connect("warrantymanagement");

                // Seed admin nếu bảng users đang rỗng
                SeedAdminIfEmpty();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Không thể kết nối Cassandra hoặc seed dữ liệu:\n" + ex.Message,
                                "Lỗi kết nối", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            using (var login = new LoginForm())
            {
                if (login.ShowDialog() == DialogResult.OK)
                {
                    var main = new MainForm
                    {
                        CurrentUsername = login.LoggedUsername,
                        CurrentRole = login.LoggedRole
                    };
                    Application.Run(main);
                }
            }

            try { DbSession?.Dispose(); } catch { }
            try { DbCluster?.Dispose(); } catch { }
        }

        private static void SeedAdminIfEmpty()
        {
            // Nếu bảng rỗng thì thêm admin/admin với role "manager"
            var rs = DbSession.Execute("SELECT user_id FROM users LIMIT 1;");
            var hasAny = rs.GetEnumerator().MoveNext();
            if (hasAny) return;

            var adminId = Guid.NewGuid().ToString();
            var hash = BCrypt.Net.BCrypt.HashPassword("admin");

            // Prepare statements cho cả 2 bảng
            var insertUsers = DbSession.Prepare(
                "INSERT INTO users (user_id, username, password_hash, role, employee_id) VALUES (?, ?, ?, ?, ?);"
            );

            //var insertUsersByUsername = DbSession.Prepare(
            //    "INSERT INTO users_by_username (username, user_id, password_hash, role, employee_id) VALUES (?, ?, ?, ?, ?);"
            //);

            // Sử dụng BatchStatement để đảm bảo tính nhất quán
            var batch = new BatchStatement()
                .Add(insertUsers.Bind(adminId, "admin", hash, "manager", "EMP-0001"));
                //.Add(insertUsersByUsername.Bind("admin", adminId, hash, "manager", "EMP-0001"));

            DbSession.Execute(batch);
        }
    }
}
