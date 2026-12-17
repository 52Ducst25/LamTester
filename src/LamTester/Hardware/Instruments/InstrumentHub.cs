using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using LamTester.Data;

namespace LamTester.Hardware.Instruments
{
    /// <summary>Thiết bị mà 1 module cần: tên ghi trong module (model, hoặc tên riêng) và loại. Kind = null: loại nào cũng được.</summary>
    public sealed class InstrumentNeed
    {
        public InstrumentNeed(string alias, InstrumentKind? kind)
        {
            Alias = (alias ?? "").Trim();
            Kind = kind;
        }

        public string Alias { get; private set; }
        public InstrumentKind? Kind { get; private set; }
    }

    /// <summary>1 dòng trên trang "Test equipment check".</summary>
    public sealed class InstrumentStatus
    {
        public string Alias { get; set; }
        public bool Ok { get; set; }
        public string Text { get; set; }
    }

    /// <summary>Giữ kết nối tới các thiết bị đo (DMM, tải, nguồn...) mà quy trình đang chọn cần.</summary>
    public sealed class InstrumentHub : IDisposable
    {
        private const int OpenLimitMs = 9000;
        internal const string NotSetUp = "Not set up on this PC: the port is not selected.";
        private readonly object _gate = new object();
        /// <summary>Tên ghi trong module → thiết bị. 2 tên có thể chỉ cùng 1 thiết bị (tên riêng và tên model).</summary>
        private readonly Dictionary<string, Instrument> _items = new Dictionary<string, Instrument>(StringComparer.OrdinalIgnoreCase);

        public InstrumentHub()
        {
        }

        /// <summary>simulated = true: mọi thiết bị đều giả lập (xem thử bước trong trình sửa quy trình).</summary>
        public InstrumentHub(bool simulated)
        {
            Simulated = simulated;
        }

        public bool Simulated { get; private set; }

        public static string TitleOf(InstrumentKind kind)
        {
            switch (kind)
            {
                case InstrumentKind.DMM: return "DMM (multimeter)";
                case InstrumentKind.Load: return "electronic load";
                case InstrumentKind.Supply: return "power supply";
                default: return "instrument";
            }
        }

        private List<Instrument> Snapshot()
        {
            lock (_gate) return _items.Values.Distinct().ToList();
        }

        /// <summary>Tên các thiết bị đang nối.</summary>
        public List<string> Names()
        {
            return Snapshot().Select(x => x.Name).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private Instrument Find(string alias)
        {
            Instrument x;
            lock (_gate) return _items.TryGetValue(alias, out x) ? x : null;
        }

        private void Release(Instrument x)
        {
            lock (_gate)
            {
                foreach (string k in _items.Where(p => p.Value == x).Select(p => p.Key).ToList()) _items.Remove(k);
            }
            x.Dispose();
        }

        /// <summary>Quên các tên của quy trình trước, mỗi thiết bị chỉ còn đúng tên của nó. Connect sẽ ghi lại tên mà quy trình này cần.</summary>
        private void ForgetNames()
        {
            lock (_gate)
            {
                List<Instrument> all = _items.Values.Distinct().ToList();
                _items.Clear();
                foreach (Instrument x in all) _items[x.Name] = x;
            }
        }

        /// <summary>Tải / nguồn mà chương trình đã bật và chưa gửi được lệnh tắt (rút cáp, máy không trả lời...).</summary>
        public List<string> StillOn()
        {
            return Snapshot().Where(x => x.MayBeOn).Select(x => x.Name).ToList();
        }

        /// <summary>Tắt tải / nguồn và bỏ mọi kết nối.</summary>
        public void ReleaseAll()
        {
            Parallel.ForEach(Snapshot(), x => Release(x));
        }

        /// <summary>Đã nối đủ thiết bị cho quy trình chưa.</summary>
        public bool Has(IEnumerable<InstrumentNeed> needs)
        {
            return Simulated || needs.All(n => Find(n.Alias) != null);
        }

        /// <summary>Nhả cổng của thiết bị không cần nữa hoặc vừa đổi cài đặt (gọi trước khi dò nguồn OWON / cổng UUT).</summary>
        public async Task ReleaseUnusedAsync(AppSettings s, IList<InstrumentNeed> needs)
        {
            if (s.Simulation != Simulated)
            {
                await Task.Run(() => ReleaseAll());
                Simulated = s.Simulation;
            }
            if (Simulated) return;
            List<InstrumentConfig> configs = InstrumentLibrary.Instruments(s);
            List<InstrumentDriver> drivers = InstrumentLibrary.Drivers(s);
            foreach (Instrument old in Snapshot())
            {
                InstrumentConfig c = InstrumentLibrary.Find(configs, old.Name);
                InstrumentDriver d = c == null ? null : drivers.FirstOrDefault(x => InstrumentLibrary.Same(x.Name, c.Driver));
                bool keep = c != null && needs.Any(n => InstrumentLibrary.Find(configs, n.Alias) == c) && old.Config.SameAs(c) &&
                            d != null && InstrumentLibrary.ToXml(new[] { d }) == InstrumentLibrary.ToXml(new[] { old.Driver });
                if (!keep) await Task.Run(() => Release(old));
            }
        }

        /// <summary>Nối các thiết bị cần dùng.</summary>
        /// <param name="usedPorts">Cổng COM đã có chủ: tên cổng → đang dùng cho việc gì.</param>
        public async Task<List<InstrumentStatus>> ConnectAsync(AppSettings s, IList<InstrumentNeed> needs, IDictionary<string, string> usedPorts)
        {
            await ReleaseUnusedAsync(s, needs);
            if (Simulated)
                return needs.Select(n => new InstrumentStatus { Alias = n.Alias, Ok = true, Text = "SIMULATION – no real instrument used" }).ToList();

            ForgetNames();
            List<InstrumentConfig> configs = InstrumentLibrary.Instruments(s);
            List<InstrumentDriver> drivers = InstrumentLibrary.Drivers(s);
            var result = new List<InstrumentStatus>();
            foreach (InstrumentNeed n in needs)
            {
                var st = new InstrumentStatus { Alias = n.Alias };
                try
                {
                    st.Text = await Connect(n, needs, configs, drivers, usedPorts);
                    st.Ok = true;
                }
                catch (Exception ex)
                {
                    st.Text = ex.Message;
                }
                result.Add(st);
            }
            return result;
        }

        /// <summary>Trả về dòng mô tả thiết bị đã nối; chưa nối được thì ném ngoại lệ có câu báo.</summary>
        private async Task<string> Connect(InstrumentNeed n, IList<InstrumentNeed> needs, List<InstrumentConfig> configs, List<InstrumentDriver> drivers, IDictionary<string, string> usedPorts)
        {
            InstrumentConfig c = InstrumentLibrary.Find(configs, n.Alias, needs);
            if (c == null)
            {
                InstrumentConfig other = InstrumentLibrary.Find(configs, n.Alias);
                if (other == null) throw new InvalidOperationException(NotSetUp);
                throw new InvalidOperationException("Not set up on this PC: '" + other.Name + "' is another " + n.Alias + ". Set up this one too, or select '" + other.Name + "' in the module.");
            }
            if (string.IsNullOrWhiteSpace(c.Address)) throw new InvalidOperationException(NotSetUp);
            InstrumentDriver d = drivers.FirstOrDefault(x => InstrumentLibrary.Same(x.Name, c.Driver));
            if (d == null) throw new InvalidOperationException("Instrument type '" + c.Driver + "' is not in the command library (Admin: Settings > Instruments).");
            if (n.Kind.HasValue && d.Kind != n.Kind.Value)
                throw new InvalidOperationException("'" + c.Name + "' is set up as " + TitleOf(d.Kind) + ", but the procedure needs a " + TitleOf(n.Kind.Value) + ".");
            string error = InstrumentLink.CheckAddress(c.Address);
            if (error != null) throw new InvalidOperationException(error);
            string address = c.Address.Trim(), owner;
            if (usedPorts.TryGetValue(address, out owner)) throw new InvalidOperationException(address + " is the port of " + owner + ". Select another port.");
            Instrument same = Snapshot().FirstOrDefault(x => InstrumentLibrary.Same(x.Config.Address, address) && !InstrumentLibrary.Same(x.Name, c.Name));
            if (same != null) throw new InvalidOperationException(address + " is already used for " + same.Name + ".");

            Instrument old = Snapshot().FirstOrDefault(x => InstrumentLibrary.Same(x.Name, c.Name));
            if (old != null)
            {
                try
                {
                    string idn = await old.PingAsync();
                    lock (_gate) _items[n.Alias] = old;
                    return idn + "  (" + address + ")";
                }
                catch (Exception)
                {
                    // mất kết nối (rút cáp, tắt máy): nối lại
                }
                await Task.Run(() => Release(old));
            }

            Task<Instrument> open = Task.Run(() => Instrument.Open(c, d));
            if (await Task.WhenAny(open, Task.Delay(OpenLimitMs)) != open)
            {
                // cổng bị treo lúc mở: bỏ qua, khi nào mở xong thì đóng lại
                Task late = open.ContinueWith(t =>
                {
                    if (t.Status == TaskStatus.RanToCompletion) t.Result.Dispose();
                    else if (t.Exception != null) t.Exception.Handle(e => true);
                });
                throw new TimeoutException(address + ": no response");
            }
            Instrument x2;
            try
            {
                x2 = await open;
            }
            catch (TimeoutException)
            {
                throw new TimeoutException(address + ": no answer to *IDN?. Check that the instrument is switched on, the cable, the address and the baud rate.");
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(address + ": " + ex.Message);
            }
            lock (_gate) _items[n.Alias] = x2;
            return x2.Idn + "  (" + address + ")";
        }

        /// <summary>Thiết bị cho module. Giả lập: tạo khi cần.</summary>
        public Instrument Get(InstrumentNeed n)
        {
            if (n.Alias.Length == 0) throw new InvalidOperationException("Select the model of the instrument in the module.");
            Instrument x = Find(n.Alias);
            if (x != null) return x;
            if (!Simulated) throw new InvalidOperationException(n.Alias + " is not connected");
            InstrumentDriver d = InstrumentLibrary.DriverOf(Session.Settings, n.Alias);
            if (d == null || (n.Kind.HasValue && d.Kind != n.Kind.Value)) d = InstrumentLibrary.DefaultFor(n.Kind ?? InstrumentKind.Other);
            x = Instrument.OpenSimulated(new InstrumentConfig { Alias = n.Alias, Driver = d.Name, Address = "SIM" }, d);
            lock (_gate) _items[n.Alias] = x;
            return x;
        }

        /// <summary>Tắt mọi tải / nguồn (POWER OFF, hết test, dừng test). Chờ tối đa 3 giây.</summary>
        public void AllOff()
        {
            Task[] t = Snapshot().Select(x => Task.Run(() => x.SafeOff())).ToArray();
            if (t.Length > 0) Task.WaitAll(t, 3000);
        }

        public void Dispose()
        {
            ReleaseAll();
        }
    }
}
