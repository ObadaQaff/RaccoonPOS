using AutoMapper;
using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.Generic;
using RaccoonWarehouse.Core.Interface;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Domain.Cashiers;
using RaccoonWarehouse.Domain.Cashiers.DTOs;
using RaccoonWarehouse.Domain.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Application.Service.Cashers
{
    public class CashierSessionService
        : GenericService<CashierSession, CashierSessionWriteDto, CashierSessionReadDto>,
          ICashierSessionService
    {
        private readonly IUOW _uow;
        private readonly IMapper _mapper;
        private readonly ApplicationDbContext _db;

        /// <summary>A session left Open/Closing longer than this is treated as forgotten.</summary>
        public const int ForgottenAfterHours = 16;

        private static string OpenSessionExistsMessage => RaccoonWarehouse.Domain.Settings.BusinessProfile.ApplyTerms(
            "توجد جلسة مفتوحة لهذا الصيدلي أو الموظف. / There is already an open or closing session for this pharmacist or employee.");

        private static readonly UserRole[] AdminCloseRoles = { UserRole.Admin, UserRole.Manager, UserRole.HR };

        public static bool CanAdminClose(UserRole? role) => role.HasValue && AdminCloseRoles.Contains(role.Value);

        /// <summary>Prefix of the note written by an administrative close.</summary>
        public const string AdminCloseNotePrefix = "إغلاق إداري: ";

        /// <summary>Closed administratively and no cash/visa count was entered yet.</summary>
        public static bool NeedsLateCount(CashierSession session)
            => session.Status == SessionStatus.Closed
                && !session.SettlementLocked
                && (session.ClosingNotes ?? string.Empty).Contains(AdminCloseNotePrefix, StringComparison.Ordinal);

        private static bool IsActiveSessionIndexViolation(DbUpdateException ex)
            => (ex.InnerException?.Message ?? ex.Message).Contains("UX_CashierSession_", StringComparison.OrdinalIgnoreCase);

        public CashierSessionService(ApplicationDbContext context, IUOW uow, IMapper mapper)
            : base(context, uow, mapper)
        {
            _db = context;
            _uow = uow;
            _mapper = mapper;
        }

        public async Task<CashierSessionReadDto> OpenSessionAsync(int cashierId, decimal startBalance)
        {
            if (startBalance < 0)
                throw new Exception("Start balance cannot be negative.");

            var employeeId = await _db.Employees.AsNoTracking()
                .Where(x => x.UserId == cashierId)
                .Select(x => (int?)x.Id)
                .FirstOrDefaultAsync();

            // ✅ Prevent multiple open sessions for the same cashier or the same employee
            // (the database enforces the same rule with filtered unique indexes).
            var hasOpen = await _db.Set<CashierSession>().AsNoTracking()
                .AnyAsync(s => (s.CashierId == cashierId || (employeeId != null && s.EmployeeId == employeeId))
                    && (s.Status == SessionStatus.Open || s.Status == SessionStatus.Closing));

            if (hasOpen)
                throw new InvalidOperationException(OpenSessionExistsMessage);

            var session = new CashierSession
            {
                CashierId = cashierId,
                EmployeeId = employeeId,
                OpenedAt = DateTime.Now,
                Status = SessionStatus.Open,
                StatrBalance = startBalance,
                EndingBalance = 0,
                ClosedAt = null
            };

            await _uow.CashierSessions.AddAsync(session);
            try
            {
                await _uow.CommitAsync();
            }
            catch (DbUpdateException ex) when (IsActiveSessionIndexViolation(ex))
            {
                // Another session was opened at the same moment (double click, second PC).
                _db.Entry(session).State = EntityState.Detached;
                throw new InvalidOperationException(OpenSessionExistsMessage);
            }

            return _mapper.Map<CashierSessionReadDto>(session);
        }

        public async Task CloseSessionAsync(int sessionId, decimal endingBalance)
        {
            if (endingBalance < 0)
                throw new Exception("Ending balance cannot be negative.");

            var session = await _uow.CashierSessions.GetByIdAsync(sessionId);

            if (session == null)
                throw new Exception("Session not found.");

            if (session.Status == SessionStatus.Closed)
                throw new Exception("Session already closed.");

            session.ClosedAt = DateTime.Now;
            session.EndingBalance = endingBalance;
            session.Status = SessionStatus.Closed;

            await _uow.CommitAsync();
        }

        public async Task CloseSessionAsync(int sessionId, CashierSessionSettlementDto settlement, CashierSessionSettlementReadDto calculated)
        {
            if (settlement.CountedCash < 0 || settlement.CountedVisa < 0)
                throw new InvalidOperationException("Closing amounts cannot be negative.");

            var session = await _uow.CashierSessions.GetByIdAsync(sessionId)
                ?? throw new InvalidOperationException("Session not found.");

            if (session.Status == SessionStatus.Closed)
                throw new InvalidOperationException("Session already closed.");

            session.ClosedAt = DateTime.Now;
            session.EndingBalance = settlement.CountedCash;
            session.ExpectedClosingBalance = calculated.ExpectedCash;
            session.DifferenceAmount = calculated.CashDifference;
            session.ExpectedVisa = calculated.ExpectedVisa;
            session.CountedVisa = settlement.CountedVisa;
            session.VisaDifference = calculated.VisaDifference;
            session.ClosingNotes = settlement.ClosingNotes;
            session.ClosedBy = settlement.ClosedBy;
            session.UpdatedBy = settlement.ClosedBy;
            session.Status = SessionStatus.Closed;

            await _uow.CommitAsync();
        }

        // ✅ Optional: get current open session for cashier
        public Task<CashierSessionReadDto?> GetOpenSessionAsync(int cashierId)
        {
            var session = _uow.CashierSessions
                .GetAllAsQueryable()
                .Where(s => s.CashierId == cashierId && s.Status == SessionStatus.Open)
                .OrderByDescending(s => s.OpenedAt)
                .FirstOrDefault();

            return Task.FromResult(session == null ? null : _mapper.Map<CashierSessionReadDto>(session));
        }



        public async Task<CashierSessionReadDto?> GetOpenSessionByCashierAsync(int cashierId)
        {
            var session = _uow.CashierSessions
                .GetAllAsQueryable()
                .Where(s => s.CashierId == cashierId && s.Status == SessionStatus.Open)
                .OrderByDescending(s => s.OpenedAt)
                .FirstOrDefault();

            return session == null ? null : _mapper.Map<CashierSessionReadDto>(session);
        }

        public async Task<CashierSessionReadDto?> GetClosingSessionByCashierAsync(int cashierId)
        {
            var session = _uow.CashierSessions
                .GetAllAsQueryable()
                .Where(s => s.CashierId == cashierId && s.Status == SessionStatus.Closing)
                .OrderByDescending(s => s.OpenedAt)
                .FirstOrDefault();

            return session == null ? null : _mapper.Map<CashierSessionReadDto>(session);
        }

        // Login: the cashier's Open/Closing sessions older than ForgottenAfterHours become Forgotten,
        // so a new session can start and the old one waits in the forgotten list for a manager.
        public async Task<CashierSessionReadDto?> MarkForgottenIfStaleAsync(int cashierId)
        {
            var now = DateTime.Now;
            var limit = now.AddHours(-ForgottenAfterHours);
            var stale = await _db.Set<CashierSession>()
                .Where(s => s.CashierId == cashierId
                    && (s.Status == SessionStatus.Open || s.Status == SessionStatus.Closing)
                    && s.OpenedAt < limit)
                .OrderByDescending(s => s.OpenedAt)
                .ToListAsync();

            if (stale.Count == 0)
                return null;

            foreach (var session in stale)
            {
                session.Status = SessionStatus.Forgotten;
                session.ClosingNotes = AppendNote(session.ClosingNotes, $"Marked forgotten at login {now:yyyy-MM-dd hh:mm tt}");
                session.UpdatedDate = now;
            }

            await _db.SaveChangesAsync();
            return _mapper.Map<CashierSessionReadDto>(stale[0]);
        }

        // Session search for the shifts screen: filtered in the database, with the cashier name.
        public async Task<List<CashierSessionReadDto>> SearchSessionsAsync(CashierSessionSearchFilter filter)
        {
            var limit = DateTime.Now.AddHours(-ForgottenAfterHours);
            var query = _db.Set<CashierSession>().AsNoTracking().AsQueryable();

            if (filter.ForgottenOnly)
                query = query.Where(s => s.Status == SessionStatus.Forgotten
                    || ((s.Status == SessionStatus.Open || s.Status == SessionStatus.Closing) && s.OpenedAt < limit));
            if (filter.From.HasValue)
                query = query.Where(s => s.OpenedAt >= filter.From.Value);
            if (filter.To.HasValue)
                query = query.Where(s => s.OpenedAt <= filter.To.Value);
            if (filter.CashierId.HasValue)
                query = query.Where(s => s.CashierId == filter.CashierId.Value);
            if (filter.Status.HasValue)
                query = query.Where(s => s.Status == filter.Status.Value);
            if (filter.EmployeeId.HasValue)
            {
                // Old sessions (before EmployeeId was stored) are matched through the employee's user.
                var employeeId = filter.EmployeeId.Value;
                var employeeUserId = await _db.Employees.AsNoTracking()
                    .Where(e => e.Id == employeeId)
                    .Select(e => e.UserId)
                    .FirstOrDefaultAsync();
                query = query.Where(s => s.EmployeeId == employeeId
                    || (s.EmployeeId == null && employeeUserId != null && s.CashierId == employeeUserId));
            }

            var rows = await query
                .OrderByDescending(s => s.OpenedAt)
                .Select(s => new
                {
                    Session = s,
                    CashierName = _db.Set<RaccoonWarehouse.Domain.Users.User>()
                        .Where(u => u.Id == s.CashierId).Select(u => u.Name).FirstOrDefault(),
                    EmployeeName = _db.Employees
                        .Where(e => e.Id == s.EmployeeId || (s.EmployeeId == null && e.UserId == s.CashierId))
                        .Select(e => e.FullName).FirstOrDefault()
                })
                .ToListAsync();

            return rows.Select(row =>
            {
                var dto = _mapper.Map<CashierSessionReadDto>(row.Session);
                dto.CashierName = row.CashierName;
                dto.EmployeeName = row.EmployeeName;
                dto.IsForgotten = row.Session.Status == SessionStatus.Forgotten
                    || ((row.Session.Status == SessionStatus.Open || row.Session.Status == SessionStatus.Closing)
                        && row.Session.OpenedAt < limit);
                dto.NeedsLateCount = NeedsLateCount(row.Session);
                return dto;
            }).ToList();
        }

        // Employees linked to a user (the ones who can open sessions), for the employee filter.
        public async Task<List<EmployeeOption>> GetSessionEmployeesAsync()
        {
            return await _db.Employees.AsNoTracking()
                .Where(e => e.UserId != null)
                .OrderBy(e => e.FullName)
                .Select(e => new EmployeeOption(e.Id, e.FullName))
                .ToListAsync();
        }

        // Sessions by employee for the HR reports: count, closed hours, cash/visa differences,
        // forgotten count, and whether the employee has an active (not forgotten) session now.
        public async Task<List<EmployeeSessionSummary>> GetEmployeeSessionSummaryAsync(DateTime from, DateTime to)
        {
            var now = DateTime.Now;
            var limit = now.AddHours(-ForgottenAfterHours);

            var rows = await _db.Set<CashierSession>().AsNoTracking()
                .Where(s => s.OpenedAt >= from && s.OpenedAt <= to)
                .Select(s => new
                {
                    s.CashierId,
                    s.Status,
                    s.OpenedAt,
                    s.ClosedAt,
                    s.DifferenceAmount,
                    s.VisaDifference,
                    EmployeeId = s.EmployeeId ?? _db.Employees
                        .Where(e => e.UserId == s.CashierId).Select(e => (int?)e.Id).FirstOrDefault(),
                    EmployeeName = _db.Employees
                        .Where(e => e.Id == s.EmployeeId || (s.EmployeeId == null && e.UserId == s.CashierId))
                        .Select(e => e.FullName).FirstOrDefault(),
                    CashierName = _db.Set<RaccoonWarehouse.Domain.Users.User>()
                        .Where(u => u.Id == s.CashierId).Select(u => u.Name).FirstOrDefault()
                })
                .ToListAsync();

            // Active right now, whatever the selected period.
            var active = await _db.Set<CashierSession>().AsNoTracking()
                .Where(s => (s.Status == SessionStatus.Open || s.Status == SessionStatus.Closing) && s.OpenedAt >= limit)
                .Select(s => new { s.CashierId, s.EmployeeId })
                .ToListAsync();
            var activeEmployees = active.Where(a => a.EmployeeId != null).Select(a => a.EmployeeId!.Value).ToHashSet();
            var activeCashiers = active.Select(a => a.CashierId).ToHashSet();

            return rows
                .GroupBy(r => r.EmployeeId.HasValue ? $"E{r.EmployeeId}" : $"U{r.CashierId}")
                .Select(g =>
                {
                    var first = g.First();
                    var hours = g.Where(r => r.Status == SessionStatus.Closed && r.ClosedAt.HasValue && r.ClosedAt.Value > r.OpenedAt)
                        .Sum(r => (decimal)(r.ClosedAt!.Value - r.OpenedAt).TotalHours);
                    var openNow = first.EmployeeId.HasValue
                        ? activeEmployees.Contains(first.EmployeeId.Value) || g.Any(r => activeCashiers.Contains(r.CashierId))
                        : activeCashiers.Contains(first.CashierId);
                    return new EmployeeSessionSummary(
                        first.EmployeeId,
                        first.EmployeeName ?? first.CashierName ?? "—",
                        g.Count(),
                        hours,
                        g.Sum(r => r.DifferenceAmount ?? 0m),
                        g.Sum(r => r.VisaDifference ?? 0m),
                        g.Count(r => r.Status == SessionStatus.Forgotten
                            || ((r.Status == SessionStatus.Open || r.Status == SessionStatus.Closing) && r.OpenedAt < limit)),
                        openNow);
                })
                .OrderBy(x => x.EmployeeName)
                .ToList();
        }

        public async Task<int> CountForgottenSessionsAsync()
        {
            var limit = DateTime.Now.AddHours(-ForgottenAfterHours);
            return await _db.Set<CashierSession>().AsNoTracking()
                .CountAsync(s => s.Status == SessionStatus.Forgotten
                    || ((s.Status == SessionStatus.Open || s.Status == SessionStatus.Closing) && s.OpenedAt < limit));
        }

        // Administrative close of a forgotten session: Manager, HR or Admin only, reason required, no cash count.
        // Settlement fields stay empty (SettlementLocked = false) so the counted cash/visa can be entered later.
        // closedAt = the real end of the shift chosen by the admin; null keeps the old behaviour (now).
        public async Task AdminCloseSessionAsync(int sessionId, int closedBy, UserRole? closedByRole, string reason, DateTime? closedAt = null)
        {
            if (!CanAdminClose(closedByRole))
                throw new UnauthorizedAccessException("الإغلاق الإداري للمدير أو الموارد البشرية أو الأدمن فقط. / Only a Manager, HR or Admin can close a session administratively.");
            if (string.IsNullOrWhiteSpace(reason))
                throw new InvalidOperationException("سبب الإغلاق مطلوب. / A closing reason is required.");

            var session = await _db.Set<CashierSession>().FirstOrDefaultAsync(s => s.Id == sessionId)
                ?? throw new InvalidOperationException("الجلسة غير موجودة. / Session not found.");

            var limit = DateTime.Now.AddHours(-ForgottenAfterHours);
            var isForgotten = session.Status == SessionStatus.Forgotten
                || ((session.Status == SessionStatus.Open || session.Status == SessionStatus.Closing) && session.OpenedAt < limit);
            if (!isForgotten)
                throw new InvalidOperationException("يمكن إغلاق الجلسات المنسية فقط من هنا. / Only forgotten sessions can be closed here.");

            var now = DateTime.Now;
            if (closedAt is DateTime at && (at < session.OpenedAt || at > now))
                throw new InvalidOperationException("وقت الإغلاق يجب أن يكون بعد وقت فتح الجلسة وألا يتجاوز الوقت الحالي. / The close time must be after the session opened and not in the future.");

            session.Status = SessionStatus.Closed;
            session.ClosedAt = closedAt ?? now;
            session.ClosedBy = closedBy;
            session.UpdatedBy = closedBy;
            session.UpdatedDate = now;
            session.ClosingNotes = AppendNote(session.ClosingNotes, AdminCloseNotePrefix + reason.Trim());

            await _db.SaveChangesAsync();
        }

        // Suggested real close time of a forgotten session: its last invoice, or the opening time when it has none.
        public async Task<DateTime> GetSuggestedCloseTimeAsync(int sessionId)
        {
            var openedAt = await _db.Set<CashierSession>().AsNoTracking()
                .Where(s => s.Id == sessionId)
                .Select(s => (DateTime?)s.OpenedAt)
                .FirstOrDefaultAsync()
                ?? throw new InvalidOperationException("الجلسة غير موجودة. / Session not found.");

            var lastInvoice = await _db.Set<RaccoonWarehouse.Domain.Invoices.Invoice>().AsNoTracking()
                .Where(i => i.CashierSessionId == sessionId)
                .Select(i => (DateTime?)i.CreatedDate)
                .MaxAsync();

            var suggested = lastInvoice is DateTime last && last > openedAt ? last : openedAt;
            var now = DateTime.Now;
            return suggested > now ? now : suggested;
        }

        private static string AppendNote(string? existing, string note)
            => string.IsNullOrWhiteSpace(existing) ? note : existing + " | " + note;

    }

    public sealed record CashierSessionSearchFilter(
        DateTime? From, DateTime? To, int? CashierId, SessionStatus? Status, bool ForgottenOnly, int? EmployeeId = null);

    public sealed record EmployeeOption(int Id, string Name);

    public sealed record EmployeeSessionSummary(
        int? EmployeeId, string EmployeeName, int Sessions, decimal Hours,
        decimal CashDifference, decimal VisaDifference, int Forgotten, bool OpenNow);

    public interface ICashierSessionService
        : IGenericService<CashierSession, CashierSessionWriteDto, CashierSessionReadDto>
    {
        Task<CashierSessionReadDto> OpenSessionAsync(int cashierId, decimal startBalance);
        Task CloseSessionAsync(int sessionId, decimal endingBalance);
        Task CloseSessionAsync(int sessionId, CashierSessionSettlementDto settlement, CashierSessionSettlementReadDto calculated);

        Task<CashierSessionReadDto?> GetOpenSessionAsync(int cashierId);
        Task<CashierSessionReadDto?> GetOpenSessionByCashierAsync(int cashierId);
        Task<CashierSessionReadDto?> GetClosingSessionByCashierAsync(int cashierId);

        Task<CashierSessionReadDto?> MarkForgottenIfStaleAsync(int cashierId);
        Task<List<CashierSessionReadDto>> SearchSessionsAsync(CashierSessionSearchFilter filter);
        Task<int> CountForgottenSessionsAsync();
        Task<List<EmployeeOption>> GetSessionEmployeesAsync();
        Task<List<EmployeeSessionSummary>> GetEmployeeSessionSummaryAsync(DateTime from, DateTime to);
        Task AdminCloseSessionAsync(int sessionId, int closedBy, UserRole? closedByRole, string reason, DateTime? closedAt = null);
        Task<DateTime> GetSuggestedCloseTimeAsync(int sessionId);

    }
}
