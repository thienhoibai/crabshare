using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace CrabShare.MockBank;

public sealed record AccountSyncItem(string AccountNo, string BatchCode, long Balance);

public sealed record PayoutCommand(string FromAccountNo, string ToBankCode, string ToAccountNo, string ToAccountName, long Amount,
    string Reference, long? Attempt);

/// <summary>Kết quả một lần ghi tiền vào: giao dịch vừa ghi và lần báo về CrabShare đang chờ gửi.</summary>
public sealed record IncomingResult(BankTransaction Transaction, long DeliveryId);

/// <summary>
/// Sổ của ngân hàng giả lập: tài khoản Lô, mã thu tiền, giao dịch, lệnh chi và hàng chờ báo về CrabShare.
/// Mọi thao tác đi qua một khoá nên không có hai lần ghi chen nhau; sau mỗi thay đổi sổ được lưu xuống file JSON
/// (khởi động lại không mất). Tiền là số nguyên VND. Ngân hàng không gọi CrabShare ở đây: việc gửi do BankDispatcher làm.
/// </summary>
public sealed class BankLedger
{
    public const string PaymentWebhookPath = "/api/webhooks/payment-provider";
    public const string PayoutWebhookPath = "/api/webhooks/payout-result";
    public const string ProviderName = "Ngân hàng giả lập (bên thứ ba)";
    public const int MaxDeliveryAttempts = 12;
    private const int KeptDeliveries = 300;

    private static readonly JsonSerializerOptions FileJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);
    private static readonly int[] RetrySeconds = [2, 5, 10, 30, 60];

    private readonly object gate = new();
    private readonly BankState state;
    private readonly string? dataFile;
    private readonly string instance;
    private readonly TimeProvider clock;
    private readonly ILogger<BankLedger> log;

    public BankLedger(IOptions<BankOptions> options, IHostEnvironment env, TimeProvider clock, ILogger<BankLedger> log)
    {
        this.clock = clock;
        this.log = log;
        var o = options.Value;
        dataFile = string.IsNullOrWhiteSpace(o.DataFile) ? null
            : Path.IsPathRooted(o.DataFile) ? o.DataFile : Path.Combine(env.ContentRootPath, o.DataFile);
        state = Load(dataFile) ?? new BankState
        {
            Settings = new BankSettings
            {
                AutoPay = o.AutoPay, AutoPayDelaySeconds = Math.Max(0, o.AutoPayDelaySeconds),
                AutoPayout = o.AutoPayout, AutoPayoutDelaySeconds = Math.Max(0, o.AutoPayoutDelaySeconds),
            },
        };
        // Mã giao dịch mang một nhãn ngẫu nhiên của lần chạy: xoá file sổ rồi chạy lại cũng không sinh trùng mã đã báo cho CrabShare.
        instance = new string(RandomNumberGenerator.GetItems<char>("0123456789ABCDEFGHJKMNPQRSTVWXYZ", 4));
    }

    private BankState? Load(string? file)
    {
        if (file is null || !File.Exists(file)) return null;
        try
        {
            return JsonSerializer.Deserialize<BankState>(File.ReadAllText(file), FileJson);
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            log.LogError(e, "Không đọc được file sổ {File}; ngân hàng bắt đầu với sổ trống", file);
            return null;
        }
    }

    private void Save()
    {
        if (dataFile is null) return;
        try
        {
            if (state.Deliveries.Count > KeptDeliveries)
                state.Deliveries.RemoveAll(d => d.Status != "Pending" && d.Id <= state.Deliveries[^KeptDeliveries].Id);
            Directory.CreateDirectory(Path.GetDirectoryName(dataFile)!);
            var temp = dataFile + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(state, FileJson));
            File.Move(temp, dataFile, overwrite: true);
        }
        catch (IOException e)
        {
            log.LogError(e, "Không lưu được file sổ {File}", dataFile);
        }
    }

    private DateTimeOffset Now() => clock.GetUtcNow();
    private string NextId(string prefix) => $"{prefix}-{instance}-{state.NextSeq++:D6}";

    // ---------- Tài khoản Lô ----------

    /// <summary>Mở tài khoản cho một Lô; gọi lại với cùng mã Lô trả lại đúng tài khoản cũ.</summary>
    public BankAccount OpenAccount(string batchCode)
    {
        batchCode = (batchCode ?? "").Trim();
        if (batchCode.Length is 0 or > 30)
            throw new BankException(400, "bank.bad_payload", "Cần mã Lô (tối đa 30 ký tự) để mở tài khoản.");
        lock (gate)
        {
            var existing = state.Accounts.FirstOrDefault(a => string.Equals(a.BatchCode, batchCode, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) return existing;
            var accountNo = "MB" + new string(batchCode.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit).ToArray());
            while (state.Accounts.Any(a => a.AccountNo == accountNo)) accountNo += "X";
            var account = new BankAccount { AccountNo = accountNo, BatchCode = batchCode, OpenedAt = Now() };
            state.Accounts.Add(account);
            Save();
            log.LogInformation("Mở tài khoản {AccountNo} cho Lô {BatchCode}", accountNo, batchCode);
            return account;
        }
    }

    /// <summary>
    /// CrabShare báo các tài khoản Lô đã có từ trước kèm số dư theo đối soát. Tài khoản chưa biết thì nhận với số dư đầu đó;
    /// tài khoản nhận tạm (chưa biết số dư đầu) thì tính lại số dư đầu; tài khoản đã biết thì giữ nguyên.
    /// </summary>
    public (int Created, int Updated) SyncAccounts(IEnumerable<AccountSyncItem> items)
    {
        lock (gate)
        {
            int created = 0, updated = 0;
            foreach (var item in items)
            {
                if (string.IsNullOrWhiteSpace(item.AccountNo) || item.AccountNo.Length > 40) continue;
                var account = state.Accounts.FirstOrDefault(a => a.AccountNo == item.AccountNo);
                if (account is null)
                {
                    state.Accounts.Add(new BankAccount
                    {
                        AccountNo = item.AccountNo, BatchCode = item.BatchCode ?? "", OpenedAt = Now(),
                        OpeningBalance = item.Balance, Adopted = true, OpeningKnown = true,
                    });
                    created++;
                }
                else if (!account.OpeningKnown)
                {
                    account.OpeningBalance = item.Balance - Movement(account.AccountNo);
                    account.OpeningKnown = true;
                    if (account.BatchCode.Length == 0) account.BatchCode = item.BatchCode ?? "";
                    updated++;
                }
            }
            if (created + updated > 0) Save();
            return (created, updated);
        }
    }

    /// <summary>Tài khoản CrabShare nhắc tới mà ngân hàng chưa biết: nhận tạm, chờ CrabShare báo số dư đầu.</summary>
    private BankAccount EnsureAccount(string accountNo)
    {
        var account = state.Accounts.FirstOrDefault(a => a.AccountNo == accountNo);
        if (account is not null) return account;
        account = new BankAccount { AccountNo = accountNo, OpenedAt = Now(), Adopted = true, OpeningKnown = false };
        state.Accounts.Add(account);
        return account;
    }

    private long Movement(string accountNo) => state.Transactions.Where(t => t.AccountNo == accountNo)
        .Sum(t => t.Direction == "In" ? t.Amount : -t.Amount);

    // ---------- Tiền vào ----------

    /// <summary>CrabShare đăng ký một mã thu tiền. Gọi lại với cùng mã đối chiếu không tạo mã thứ hai.</summary>
    public PaymentIntent RegisterIntent(string accountNo, long amount, string referenceCode, DateTimeOffset expiresAt)
    {
        referenceCode = (referenceCode ?? "").Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(accountNo) || accountNo.Length > 40 || amount <= 0 || referenceCode.Length is 0 or > 13)
            throw new BankException(400, "bank.bad_payload", "Mã thu tiền cần accountNo, amount nguyên đồng lớn hơn 0 và referenceCode tối đa 13 ký tự.");
        lock (gate)
        {
            var existing = state.Intents.FirstOrDefault(i => i.ReferenceCode == referenceCode);
            if (existing is not null) return existing;
            EnsureAccount(accountNo);
            var now = Now();
            var intent = new PaymentIntent
            {
                ReferenceCode = referenceCode, AccountNo = accountNo, Amount = amount, ExpiresAt = expiresAt, CreatedAt = now,
                PayAt = state.Settings.AutoPay ? now.AddSeconds(state.Settings.AutoPayDelaySeconds) : null,
            };
            state.Intents.Add(intent);
            Save();
            return intent;
        }
    }

    /// <summary>
    /// Người trả chuyển khoản cho một mã thu tiền ngay bây giờ. Mã chưa đăng ký thì cần kèm tài khoản và số tiền.
    /// Mã đã trả rồi thì trả lại giao dịch cũ, không chuyển lần hai.
    /// </summary>
    public IncomingResult PayIntent(string referenceCode, long? amount = null, string? accountNo = null)
    {
        referenceCode = (referenceCode ?? "").Trim().ToUpperInvariant();
        lock (gate)
        {
            var intent = state.Intents.FirstOrDefault(i => i.ReferenceCode == referenceCode);
            if (intent is null)
            {
                if (string.IsNullOrWhiteSpace(accountNo) || amount is not > 0)
                    throw new BankException(404, "bank.intent_not_found", $"Ngân hàng chưa có mã thu tiền {referenceCode}.");
                EnsureAccount(accountNo);
                intent = new PaymentIntent
                {
                    ReferenceCode = referenceCode, AccountNo = accountNo, Amount = amount.Value, ExpiresAt = Now().AddDays(1), CreatedAt = Now(),
                };
                state.Intents.Add(intent);
            }
            if (intent is { Status: "Paid", TxnId: { } paidTxn })
            {
                var old = state.Transactions.First(t => t.TxnId == paidTxn);
                var delivery = state.Deliveries.LastOrDefault(d => d.Kind == "payment" && d.Body.Contains(paidTxn));
                return new IncomingResult(old, delivery?.Id ?? Enqueue("payment", PaymentWebhookPath, $"Báo có {paidTxn}", PaymentBody(old)));
            }
            var result = RecordIncoming(intent.AccountNo, amount ?? intent.Amount, $"{intent.ReferenceCode} chuyen khoan", "Người chuyển khoản");
            MarkPaid(intent, result.Transaction.TxnId);
            Save();
            return result;
        }
    }

    /// <summary>
    /// Chuyển khoản tay từ trang ngân hàng: ghi tiền vào tài khoản Lô với nội dung tuỳ ý rồi báo có cho CrabShare.
    /// Nội dung có mã thu tiền đang chờ của đúng tài khoản thì mã đó coi như đã trả (ngân hàng không tự chuyển lần nữa).
    /// </summary>
    public IncomingResult Transfer(string accountNo, long amount, string? content)
    {
        accountNo = (accountNo ?? "").Trim();
        content = (content ?? "").Trim();
        if (accountNo.Length is 0 or > 40 || amount <= 0 || content.Length > 200)
            throw new BankException(400, "bank.bad_payload", "Chuyển khoản cần số tài khoản Lô, số tiền nguyên đồng lớn hơn 0 và nội dung tối đa 200 ký tự.");
        lock (gate)
        {
            if (state.Accounts.All(a => a.AccountNo != accountNo))
                throw new BankException(404, "bank.account_not_found", $"Ngân hàng không có tài khoản {accountNo}.");
            var result = RecordIncoming(accountNo, amount, content, "Chuyển khoản tay");
            var upper = content.ToUpperInvariant();
            var intent = state.Intents.FirstOrDefault(i => i.Status == "Pending" && i.AccountNo == accountNo && upper.Contains(i.ReferenceCode));
            if (intent is not null) MarkPaid(intent, result.Transaction.TxnId);
            Save();
            return result;
        }
    }

    /// <summary>
    /// Tiền thu qua cổng thanh toán bên ngoài (VNPAY) đã về tài khoản của Lô: ghi có vào sổ, KHÔNG báo ngược về CrabShare
    /// (CrabShare đã ghi nhận từ chính cổng thu). Gọi lại với cùng mã giao dịch của cổng thu thì trả lại giao dịch cũ.
    /// </summary>
    public BankTransaction RecordCredit(string accountNo, long amount, string externalRef, string? content, DateTimeOffset? occurredAt)
    {
        accountNo = (accountNo ?? "").Trim();
        externalRef = (externalRef ?? "").Trim();
        if (accountNo.Length is 0 or > 40 || amount <= 0 || externalRef.Length is 0 or > 60 || (content?.Length ?? 0) > 200)
            throw new BankException(400, "bank.bad_payload", "Ghi có cần accountNo, amount nguyên đồng lớn hơn 0 và providerTxnId của cổng thu.");
        lock (gate)
        {
            var existing = state.Transactions.FirstOrDefault(t => t.ExternalRef == externalRef);
            if (existing is not null) return existing;
            EnsureAccount(accountNo);
            var txn = new BankTransaction
            {
                TxnId = NextId("MBI"), AccountNo = accountNo, Direction = "In", Amount = amount, Content = (content ?? "").Trim(),
                Counterparty = "Cổng thanh toán VNPAY", OccurredAt = occurredAt ?? Now(), ExternalRef = externalRef,
            };
            state.Transactions.Add(txn);
            Save();
            return txn;
        }
    }

    private IncomingResult RecordIncoming(string accountNo, long amount, string content, string counterparty)
    {
        var txn = new BankTransaction
        {
            TxnId = NextId("MBI"), AccountNo = accountNo, Direction = "In", Amount = amount, Content = content,
            Counterparty = counterparty, OccurredAt = Now(),
        };
        state.Transactions.Add(txn);
        return new IncomingResult(txn, Enqueue("payment", PaymentWebhookPath, $"Báo có {txn.TxnId}", PaymentBody(txn)));
    }

    private static void MarkPaid(PaymentIntent intent, string txnId)
    {
        intent.Status = "Paid";
        intent.TxnId = txnId;
        intent.PayAt = null;
    }

    private static string PaymentBody(BankTransaction t) => JsonSerializer.Serialize(new
    {
        providerTxnId = t.TxnId, accountNo = t.AccountNo, amount = t.Amount, content = t.Content, occurredAt = t.OccurredAt,
    }, WireJson);

    // ---------- Tiền ra ----------

    /// <summary>
    /// Nhận một lệnh chi. Chống gửi trùng theo mã tham chiếu: lệnh cùng mã đang chờ hoặc đã chi thì trả lại lệnh cũ;
    /// lệnh cùng mã đã bị từ chối thì đây là lần gửi lại và được xử lý như lệnh mới.
    /// Bật tự động với độ trễ 0 thì thực hiện ngay và trả kết quả trong chính lần gọi này.
    /// </summary>
    public PayoutOrder CreatePayout(PayoutCommand c)
    {
        if (string.IsNullOrWhiteSpace(c.FromAccountNo) || c.FromAccountNo.Length > 40 || c.Amount <= 0
            || string.IsNullOrWhiteSpace(c.Reference) || c.Reference.Length > 40 || string.IsNullOrWhiteSpace(c.ToAccountNo))
            throw new BankException(400, "bank.bad_payload", "Lệnh chi cần fromAccountNo, toAccountNo, amount nguyên đồng lớn hơn 0 và reference.");
        lock (gate)
        {
            var last = state.Payouts.LastOrDefault(p => p.Reference == c.Reference);
            if (last is { Status: "Succeeded" }) return last;
            if (last is { Status: "Pending" })
            {
                // CrabShare gửi lại khi lệnh trước còn chờ (ví dụ nó chạy lại giao dịch CSDL): vẫn là lệnh đó, ghi dấu lần gửi mới nhất
                // để kết quả báo về khớp với lần gửi mà CrabShare đang chờ.
                if (c.Attempt is not null && c.Attempt != last.Attempt)
                {
                    last.Attempt = c.Attempt;
                    Save();
                }
                return last;
            }
            EnsureAccount(c.FromAccountNo);
            var now = Now();
            var order = new PayoutOrder
            {
                PayoutId = NextId("MBL"), Reference = c.Reference, Attempt = c.Attempt, FromAccountNo = c.FromAccountNo,
                ToBankCode = c.ToBankCode ?? "", ToAccountNo = c.ToAccountNo, ToAccountName = c.ToAccountName ?? "", Amount = c.Amount,
                CreatedAt = now,
                ExecuteAt = state.Settings.AutoPayout ? now.AddSeconds(state.Settings.AutoPayoutDelaySeconds) : null,
            };
            state.Payouts.Add(order);
            if (state.Settings is { AutoPayout: true, AutoPayoutDelaySeconds: 0 })
                Settle(order, notify: false);
            Save();
            return order;
        }
    }

    /// <summary>Thực hiện một lệnh chi đang chờ (bấm tay trên trang).</summary>
    public PayoutOrder ExecutePayout(string payoutId) => Decide(payoutId, null);

    /// <summary>Từ chối một lệnh chi đang chờ, kèm lý do.</summary>
    public PayoutOrder RejectPayout(string payoutId, string? reason)
        => Decide(payoutId, string.IsNullOrWhiteSpace(reason) ? "Ngân hàng từ chối lệnh chi." : reason.Trim());

    private PayoutOrder Decide(string payoutId, string? rejectReason)
    {
        lock (gate)
        {
            var order = state.Payouts.FirstOrDefault(p => p.PayoutId == payoutId)
                        ?? throw new BankException(404, "bank.payout_not_found", "Không tìm thấy lệnh chi.");
            if (order.Status != "Pending")
                throw new BankException(409, "bank.payout_already_decided", $"Lệnh chi đã ở trạng thái {order.Status}.");
            if (rejectReason is null) Settle(order, notify: true);
            else Fail(order, rejectReason);
            Save();
            return order;
        }
    }

    /// <summary>Chi tiền: ghi giao dịch ra khỏi tài khoản Lô. Công tắc "từ chối lệnh kế tiếp" đang bật thì lệnh này bị từ chối, một lần.</summary>
    private void Settle(PayoutOrder order, bool notify)
    {
        if (state.Settings.RejectNextPayout)
        {
            state.Settings.RejectNextPayout = false;
            Fail(order, "Ngân hàng từ chối: không xác nhận được tài khoản nhận.", notify);
            return;
        }
        var now = Now();
        var txn = new BankTransaction
        {
            TxnId = NextId("MBO"), AccountNo = order.FromAccountNo, Direction = "Out", Amount = order.Amount,
            Content = order.Reference, Counterparty = $"{order.ToAccountName} · {order.ToBankCode} {order.ToAccountNo}".Trim(),
            OccurredAt = now, PayoutId = order.PayoutId,
        };
        state.Transactions.Add(txn);
        order.Status = "Succeeded";
        order.TxnId = txn.TxnId;
        order.CompletedAt = now;
        order.ExecuteAt = null;
        if (notify) Enqueue("payout", PayoutWebhookPath, $"Đã chi {order.Reference}", PayoutBody(order, now));
    }

    private void Fail(PayoutOrder order, string reason, bool notify = true)
    {
        var now = Now();
        order.Status = "Failed";
        order.Error = reason;
        order.CompletedAt = now;
        order.ExecuteAt = null;
        if (notify) Enqueue("payout", PayoutWebhookPath, $"Từ chối {order.Reference}", PayoutBody(order, now));
    }

    private static string PayoutBody(PayoutOrder o, DateTimeOffset occurredAt) => JsonSerializer.Serialize(new
    {
        providerTxnId = o.TxnId ?? o.PayoutId, reference = o.Reference, accountNo = o.FromAccountNo, amount = o.Amount,
        status = o.Status, error = o.Error, occurredAt, attempt = o.Attempt,
    }, WireJson);

    // ---------- Việc tự động ----------

    /// <summary>Làm các việc đã tới giờ: mã thu tiền quá hạn thì đóng, mã tới giờ thì tự chuyển khoản, lệnh chi tới giờ thì tự chi.</summary>
    public int RunDue()
    {
        lock (gate)
        {
            var now = Now();
            var done = 0;
            foreach (var intent in state.Intents.Where(i => i.Status == "Pending").ToList())
            {
                if (intent.ExpiresAt <= now)
                {
                    intent.Status = "Expired";
                    intent.PayAt = null;
                    done++;
                }
                else if (intent.PayAt is { } due && due <= now)
                {
                    var result = RecordIncoming(intent.AccountNo, intent.Amount, $"{intent.ReferenceCode} chuyen khoan", "Người chuyển khoản (tự động)");
                    MarkPaid(intent, result.Transaction.TxnId);
                    done++;
                }
            }
            foreach (var order in state.Payouts.Where(p => p.Status == "Pending" && p.ExecuteAt is { } due && due <= now).ToList())
            {
                Settle(order, notify: true);
                done++;
            }
            if (done > 0) Save();
            return done;
        }
    }

    public BankSettings UpdateSettings(bool? autoPay, int? autoPayDelaySeconds, bool? autoPayout, int? autoPayoutDelaySeconds, bool? rejectNextPayout)
    {
        lock (gate)
        {
            var s = state.Settings;
            var now = Now();
            if (autoPayDelaySeconds is { } payDelay) s.AutoPayDelaySeconds = Math.Clamp(payDelay, 0, 600);
            if (autoPayoutDelaySeconds is { } outDelay) s.AutoPayoutDelaySeconds = Math.Clamp(outDelay, 0, 600);
            if (rejectNextPayout is { } reject) s.RejectNextPayout = reject;
            if (autoPay is { } pay && pay != s.AutoPay)
            {
                s.AutoPay = pay;
                foreach (var intent in state.Intents.Where(i => i.Status == "Pending"))
                    intent.PayAt = pay ? now.AddSeconds(s.AutoPayDelaySeconds) : null;
            }
            if (autoPayout is { } pays && pays != s.AutoPayout)
            {
                s.AutoPayout = pays;
                foreach (var order in state.Payouts.Where(p => p.Status == "Pending"))
                    order.ExecuteAt = pays ? now.AddSeconds(s.AutoPayoutDelaySeconds) : null;
            }
            Save();
            return Clone(s);
        }
    }

    // ---------- Báo về CrabShare ----------

    private long Enqueue(string kind, string path, string label, string body)
    {
        var now = Now();
        var delivery = new WebhookDelivery
        {
            Id = state.NextSeq++, Kind = kind, Path = path, Label = label, Body = body, CreatedAt = now, NextAttemptAt = now,
        };
        state.Deliveries.Add(delivery);
        return delivery.Id;
    }

    /// <summary>Các lần báo đang chờ và đã tới giờ gửi.</summary>
    public IReadOnlyList<WebhookDelivery> DueDeliveries()
    {
        lock (gate)
        {
            var now = Now();
            return state.Deliveries.Where(d => d.Status == "Pending" && d.NextAttemptAt <= now).Select(Clone).ToList();
        }
    }

    public WebhookDelivery? FindDelivery(long id)
    {
        lock (gate)
            return state.Deliveries.FirstOrDefault(d => d.Id == id) is { } d ? Clone(d) : null;
    }

    /// <summary>
    /// Ghi kết quả một lần gửi. 2xx là xong. 4xx là CrabShare từ chối (sai chữ ký, sai dữ liệu): không tự gửi lại.
    /// Lỗi mạng hoặc 5xx thì gửi lại theo lịch giãn dần, hết <see cref="MaxDeliveryAttempts"/> lần thì thôi.
    /// </summary>
    public WebhookDelivery RecordDelivery(long id, int? statusCode, string? response, string? error)
    {
        lock (gate)
        {
            var d = state.Deliveries.First(x => x.Id == id);
            var now = Now();
            d.Attempts++;
            d.LastStatusCode = statusCode;
            d.LastResponse = response is { Length: > 600 } ? response[..600] : response;
            d.LastError = error;
            if (statusCode is >= 200 and < 300)
            {
                d.Status = "Delivered";
                d.DeliveredAt = now;
            }
            else if (statusCode is >= 400 and < 500 and not (408 or 429))
                d.Status = "Rejected";
            else if (d.Attempts >= MaxDeliveryAttempts)
                d.Status = "GaveUp";
            else
            {
                d.Status = "Pending";
                d.NextAttemptAt = now.AddSeconds(RetrySeconds[Math.Min(d.Attempts - 1, RetrySeconds.Length - 1)]);
            }
            Save();
            return Clone(d);
        }
    }

    /// <summary>Phát lại một lần báo (để chứng minh CrabShare chỉ ghi một giao dịch): tạo một lần gửi mới với đúng thân cũ.</summary>
    public long Replay(long id)
    {
        lock (gate)
        {
            var d = state.Deliveries.FirstOrDefault(x => x.Id == id)
                    ?? throw new BankException(404, "bank.delivery_not_found", "Không tìm thấy lần báo này.");
            var label = d.Label.StartsWith("Phát lại", StringComparison.Ordinal) ? d.Label : $"Phát lại: {d.Label}";
            var copy = Enqueue(d.Kind, d.Path, label, d.Body);
            Save();
            return copy;
        }
    }

    // ---------- Trang ngân hàng ----------

    public object Snapshot(string crabShareBaseUrl)
    {
        lock (gate)
        {
            var movements = state.Transactions.GroupBy(t => t.AccountNo).ToDictionary(g => g.Key, g => new
            {
                In = g.Where(t => t.Direction == "In").Sum(t => t.Amount),
                Out = g.Where(t => t.Direction == "Out").Sum(t => t.Amount),
            });
            return new
            {
                now = Now(),
                crabShareBaseUrl,
                settings = Clone(state.Settings),
                accounts = state.Accounts.OrderByDescending(a => a.OpenedAt).Select(a =>
                {
                    var m = movements.GetValueOrDefault(a.AccountNo);
                    long moneyIn = m?.In ?? 0, moneyOut = m?.Out ?? 0;
                    return new
                    {
                        a.AccountNo, a.BatchCode, a.OpenedAt, a.Adopted, a.OpeningKnown, a.OpeningBalance,
                        moneyIn, moneyOut, balance = a.OpeningBalance + moneyIn - moneyOut,
                    };
                }).ToList(),
                intents = state.Intents.Where(i => i.Status == "Pending").OrderByDescending(i => i.CreatedAt).Take(50).ToList(),
                payouts = state.Payouts.AsEnumerable().Reverse().Take(50).ToList(),
                transactions = state.Transactions.AsEnumerable().Reverse().Take(100).ToList(),
                deliveries = state.Deliveries.AsEnumerable().Reverse().Take(50).ToList(),
            };
        }
    }

    public PayoutOrder? FindPayout(string payoutId)
    {
        lock (gate) return state.Payouts.FirstOrDefault(p => p.PayoutId == payoutId);
    }

    public BankAccount? FindAccount(string accountNo)
    {
        lock (gate) return state.Accounts.FirstOrDefault(a => a.AccountNo == accountNo);
    }

    public long BalanceOf(string accountNo)
    {
        lock (gate)
            return (state.Accounts.FirstOrDefault(a => a.AccountNo == accountNo)?.OpeningBalance ?? 0) + Movement(accountNo);
    }

    private static WebhookDelivery Clone(WebhookDelivery d) => new()
    {
        Id = d.Id, Kind = d.Kind, Path = d.Path, Label = d.Label, Body = d.Body, Status = d.Status, Attempts = d.Attempts,
        CreatedAt = d.CreatedAt, NextAttemptAt = d.NextAttemptAt, DeliveredAt = d.DeliveredAt, LastStatusCode = d.LastStatusCode,
        LastResponse = d.LastResponse, LastError = d.LastError,
    };

    private static BankSettings Clone(BankSettings s) => new()
    {
        AutoPay = s.AutoPay, AutoPayDelaySeconds = s.AutoPayDelaySeconds, AutoPayout = s.AutoPayout,
        AutoPayoutDelaySeconds = s.AutoPayoutDelaySeconds, RejectNextPayout = s.RejectNextPayout,
    };
}
