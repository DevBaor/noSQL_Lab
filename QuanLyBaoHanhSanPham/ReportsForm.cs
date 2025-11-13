using Cassandra;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Windows.Forms;

namespace QuanLyBaoHanhSanPham
{
    public partial class ReportsForm : Form
    {
        private ISession _db => Program.DbSession;

        // Dùng để hiển thị tháng trong ComboBox nhưng vẫn giữ được "giá trị thô" từ DB
        private class MonthItem
        {
            public object Raw { get; set; }   // giá trị đúng như DB (string/int/…)
            public string Text { get; set; }  // hiển thị
            public override string ToString() => Text;
        }

        // Giữ cấu hình đã dò
        private string _sourceTable = "replaced_parts_by_part_and_month";
        private string _colMonth = "month";
        private string _colPart = "part_code";

        public ReportsForm()
        {
            InitializeComponent();
        }

        private void ReportsForm_Load(object sender, EventArgs e)
        {
            try
            {
                if (_db == null) return;

                // 1) Chọn bảng nguồn đang có dữ liệu
                _sourceTable = PickSourceTable();

                // 2) Dò tên cột
                DetectColumns(_sourceTable, out _colPart, out _colMonth);

                // 3) Nạp tháng từ DB (giữ nguyên giá trị cột)
                LoadMonthsFromDb(_sourceTable, _colMonth);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi khởi tạo báo cáo: " + ex.Message, "Báo cáo",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void btnRun_Click(object sender, EventArgs e)
        {
            var part = (txtPart.Text ?? "").Trim();
            var sel = cmbMonth.SelectedItem as MonthItem;

            if (sel == null)
            {
                MessageBox.Show("Vui lòng chọn giá trị tháng từ danh sách.", "Báo cáo",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var monthRaw = sel.Raw;   // giá trị y nguyên từ DB
            var monthText = sel.Text; // để hiển thị trạng thái

            try
            {
                if (_db == null)
                {
                    MessageBox.Show("Chưa kết nối cơ sở dữ liệu.", "Báo cáo",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                RowSet rs;

                // Nếu là bảng tổng hợp
                if (string.Equals(_sourceTable, "replaced_parts_by_part_and_month", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.IsNullOrEmpty(part) && !string.IsNullOrEmpty(_colPart))
                    {
                        rs = _db.Execute(new SimpleStatement(
                            $"SELECT * FROM {_sourceTable} WHERE {_colPart} = ? AND {_colMonth} = ? ALLOW FILTERING;",
                            part, monthRaw));
                    }
                    else
                    {
                        rs = _db.Execute(new SimpleStatement(
                            $"SELECT * FROM {_sourceTable} WHERE {_colMonth} = ? ALLOW FILTERING;",
                            monthRaw));
                    }
                }
                else // replaced_parts (bảng chi tiết)
                {
                    if (!string.IsNullOrEmpty(part))
                    {
                        rs = _db.Execute(new SimpleStatement(
                            $"SELECT * FROM {_sourceTable} WHERE part_code = ? AND {_colMonth} = ? ALLOW FILTERING;",
                            part, monthRaw));
                    }
                    else
                    {
                        rs = _db.Execute(new SimpleStatement(
                            $"SELECT * FROM {_sourceTable} WHERE {_colMonth} = ? ALLOW FILTERING;",
                            monthRaw));
                    }
                }

                var dt = RowSetToDataTable(rs);
                grid.DataSource = dt;
                grid.ClearSelection();
                grid.CurrentCell = null;
                lblStatus.Text = $"Kết quả: {dt.Rows.Count} dòng cho tháng {monthText}" +
                                 (string.IsNullOrEmpty(part) ? "" : $", linh kiện '{part}'");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Lỗi chạy báo cáo: " + ex.Message, "Báo cáo",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // ---- Helpers ----

        // Chọn bảng có dữ liệu: ưu tiên bảng tổng hợp; nếu rỗng, chuyển qua bảng chi tiết.
        private string PickSourceTable()
        {
            // Thử bảng tổng hợp
            try
            {
                var rs = _db.Execute(new SimpleStatement(
                    "SELECT * FROM replaced_parts_by_part_and_month LIMIT 1;"));
                if (rs != null && rs.GetEnumerator().MoveNext())
                    return "replaced_parts_by_part_and_month";
            }
            catch { /* bảng không tồn tại hoặc lỗi quyền… */ }

            // Fallback: bảng chi tiết
            try
            {
                var rs = _db.Execute(new SimpleStatement(
                    "SELECT * FROM replaced_parts LIMIT 1;"));
                if (rs != null && rs.GetEnumerator().MoveNext())
                    return "replaced_parts";
            }
            catch { }

            // Mặc định (nếu cả hai đều không đọc được)
            return "replaced_parts_by_part_and_month";
        }

        // Dò tên cột part & tháng, không đoán kiểu — chỉ lấy tên để query.
        private void DetectColumns(string table, out string partCol, out string monthCol)
        {
            partCol = "part_code";
            monthCol = "month";
            try
            {
                var rs = _db.Execute(new SimpleStatement($"SELECT * FROM {table} LIMIT 1;"));
                var cols = rs.Columns.Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

                // part
                if (cols.Contains("part_code")) partCol = "part_code";
                else if (cols.Contains("part")) partCol = "part";
                else partCol = null; // có thể null với 1 số schema tổng hợp theo tháng không phân tách part

                // month
                if (cols.Contains("month")) monthCol = "month";
                else if (cols.Contains("yyyymm")) monthCol = "yyyymm";
                else monthCol = "month";
            }
            catch
            {
                // giữ mặc định
            }
        }

        // Nạp toàn bộ giá trị tháng đang có trong DB (giữ nguyên giá trị thô)
        private void LoadMonthsFromDb(string table, string monthCol)
        {
            cmbMonth.Items.Clear();

            // Lấy một “rổ” dữ liệu rồi distinct phía client
            var rs = _db.Execute(new SimpleStatement(
                $"SELECT {monthCol} FROM {table} LIMIT 5000;"));

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var items = new List<MonthItem>();

            foreach (var row in rs)
            {
                object raw = null;

                // cố gắng lấy object để giữ đúng kiểu
                try { raw = row.GetValue<object>(monthCol); }
                catch
                {
                    try { raw = row.GetValue<string>(monthCol); } catch { }
                }

                if (raw == null) continue;

                var text = raw.ToString(); // hiển thị nguyên văn
                if (seen.Add(text))
                    items.Add(new MonthItem { Raw = raw, Text = text });
            }

            // Sắp xếp cho dễ nhìn (theo text)
            items = items.OrderByDescending(i => i.Text).ToList();

            foreach (var it in items) cmbMonth.Items.Add(it);
            if (cmbMonth.Items.Count > 0) cmbMonth.SelectedIndex = 0;
        }

        private DataTable RowSetToDataTable(RowSet rs)
        {
            var dt = new DataTable();
            if (rs == null) return dt;

            var colDefs = rs.Columns.ToList();
            if (colDefs.Count == 0) return dt;

            foreach (var c in colDefs)
                dt.Columns.Add(c.Name);

            foreach (var row in rs)
            {
                var values = new object[colDefs.Count];
                for (int i = 0; i < colDefs.Count; i++)
                {
                    var colName = colDefs[i].Name;
                    try
                    {
                        if (row.IsNull(colName))
                        {
                            values[i] = null;
                        }
                        else
                        {
                            // Lấy object “nguyên bản”
                            var raw = row.GetValue<object>(colName);

                            // Nếu là cột replaced_at thì chuyển sang giờ bình thường
                            if (string.Equals(colName, "replaced_at", StringComparison.OrdinalIgnoreCase))
                                values[i] = FormatHumanTime(raw);
                            else
                                values[i] = raw;
                        }
                    }
                    catch
                    {
                        values[i] = null;
                    }
                }
                dt.Rows.Add(values);
            }
            return dt;
        }


        private static string FormatHumanTime(object val)
        {
            if (val == null) return null;

            // timeuuid trong Cassandra driver trả về Guid
            if (val is Guid g)
            {
                try
                {
                    // Lấy thời điểm từ timeuuid, sau đó chuyển sang local
                    var timeUuid = TimeUuid.Parse(g.ToString());
                    var dto = timeUuid.GetDate();
                    return dto.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                }
                catch { /* fall through */ }
            }

            // Cassandra timestamp có thể về DateTime hoặc DateTimeOffset
            if (val is DateTimeOffset dto2)
                return dto2.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

            if (val is DateTime dt)
            {
                // Nếu là UTC thì ToLocalTime sẽ tự đổi; nếu Local sẽ giữ nguyên
                return dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            }

            // Nếu là chuỗi ISO… thì cứ trả nguyên văn
            return val.ToString();
        }



    }
}
