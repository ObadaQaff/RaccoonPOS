using AutoMapper;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using RaccoonWarehouse.Application.Service.Generic;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Core.Interface;
using RaccoonWarehouse.Core.Permissions;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Data.Repository;
using RaccoonWarehouse.Domain.Enums;
using RaccoonWarehouse.Domain.Employees;
using RaccoonWarehouse.Domain.Users;
using RaccoonWarehouse.Domain.Users.DTOs;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Application.Service.Users
{
    public class UserService : GenericService<User, UserWriteDto, UserReadDto>, IUserService
    {
        public const string UserNumberUnavailableMessage = "This user number is already used by another account.";
        private const int MaxUserNumberAllocationAttempts = 64;

        private readonly IUOW _uow;
        private readonly IMapper _mapper;
        private readonly IPermissionService _permissions;
        private readonly IUserSession _session;

        public UserService(ApplicationDbContext context, IUOW uow, IMapper mapper, IPermissionService permissions, IUserSession session) : base(context, uow, mapper)
        {
            _uow = uow;
            _mapper = mapper;
            _permissions = permissions;
            _session = session;
        }

        private bool CanManageUsers => _permissions.HasPermission("Users.UserManagement", PermissionLevel.Manage);

        private bool CanManageRoles => _permissions.HasPermission("Users.AccountRoles", PermissionLevel.Admin)
            || _permissions.HasPermission("Users.UserManagement", PermissionLevel.Admin);

        public override async Task<Result<UserWriteDto>> CreateAsync(UserWriteDto dto)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    return await base.CreateAsync(dto);
                }
                catch (DbUpdateException ex) when (dto.UserNumber == 0 && IsUserNumberConflict(ex))
                {
                    DetachFailedUsers(ex);

                    // SQL Server consumes the colliding sequence value even when the insert fails.
                    if (attempt == MaxUserNumberAllocationAttempts - 1)
                        throw;
                }
            }
        }

        public override async Task<Result<UserWriteDto>> UpdateAsync(UserWriteDto dto)
        {
            if (!CanManageUsers && _session.CurrentUserId != dto.Id)
                return Result<UserWriteDto>.Fail("You can only update your own profile.");

            if (CanManageUsers)
            {
                var current = await _context.Set<User>().FindAsync(dto.Id);
                if (current == null)
                    return Result<UserWriteDto>.Fail("User was not found.");

                if (dto.UserNumber < 0)
                    return Result<UserWriteDto>.Fail("Enter a whole user number greater than zero.");

                if (dto.UserNumber == 0)
                    dto.UserNumber = current.UserNumber;

                if (dto.UserNumber != current.UserNumber)
                {
                    var identifier = dto.UserNumber.ToString(CultureInfo.InvariantCulture);
                    if (await _context.Set<User>().AnyAsync(user => user.Id != dto.Id &&
                        (user.UserNumber == dto.UserNumber || user.Name == identifier || user.PhoneNumber == identifier)))
                    {
                        return Result<UserWriteDto>.Fail(UserNumberUnavailableMessage);
                    }
                }

                try
                {
                    return await base.UpdateAsync(dto);
                }
                catch (DbUpdateException ex) when (IsUserNumberConflict(ex))
                {
                    DetachFailedUsers(ex);
                    return Result<UserWriteDto>.Fail(UserNumberUnavailableMessage);
                }
            }

            var profileResult = await UpdateMyProfileAsync(dto.Id, dto.Name, dto.PhoneNumber, dto.Password);
            return profileResult.Success
                ? Result<UserWriteDto>.Ok(dto, profileResult.Message)
                : Result<UserWriteDto>.Fail(profileResult.Message);
        }

        private static bool IsUserNumberConflict(DbUpdateException exception) =>
            exception.InnerException is SqlException { Number: 2601 or 2627 } sqlException &&
            (sqlException.Message.Contains("'IX_User_UserNumber'", StringComparison.OrdinalIgnoreCase) ||
             sqlException.Message.Contains("'IX_Users_UserNumber'", StringComparison.OrdinalIgnoreCase));

        private static void DetachFailedUsers(DbUpdateException exception)
        {
            foreach (var entry in exception.Entries.Where(entry => entry.Entity is User))
                entry.State = EntityState.Detached;
        }

        public async Task<Result> UpdateMyProfileAsync(int userId, string name, string? phoneNumber, string? newPassword, string? nationalId = null, string? address = null, string? email = null, CancellationToken cancellationToken = default)
        {
            if (_session.CurrentUserId != userId)
                return Result.Fail("You can only update your own profile.");
            if (string.IsNullOrWhiteSpace(name))
                return Result.Fail("Name is required.");

            var user = await _uow.GetRepository<User>().GetByIdAsync(userId);
            if (user == null)
                return Result.Fail("User was not found.");

            user.Name = name.Trim();
            user.PhoneNumber = string.IsNullOrWhiteSpace(phoneNumber) ? null : phoneNumber.Trim();
            if (!string.IsNullOrWhiteSpace(newPassword))
                user.Password = newPassword;

            var employee = await _context.Set<Employee>().FirstOrDefaultAsync(x => x.UserId == userId, cancellationToken);
            if (employee != null)
            {
                employee.FullName = user.Name;
                employee.PhoneNumber = user.PhoneNumber ?? string.Empty;
                employee.NationalId = nationalId?.Trim();
                employee.Address = address?.Trim();
                employee.Email = email?.Trim();
                employee.UpdatedDate = DateTime.Now;
            }

            user.UpdatedDate = DateTime.Now;
            await _uow.CommitAsync();
            return Result.Ok("Profile updated.");
        }

        public async Task<Result> UpdateRoleAsync(int userId, UserRole role, CancellationToken cancellationToken = default)
        {
            if (!CanManageRoles)
                return Result.Fail("Changing user roles requires administrator permission.");

            var user = await _uow.GetRepository<User>().GetByIdAsync(userId);
            if (user == null)
                return Result.Fail("User was not found.");

            user.Role = role;
            await _uow.CommitAsync();
            return Result.Ok("User role updated.");
        }
    }

    public interface IUserService : IGenericService<User, UserWriteDto, UserReadDto>
    {
        Task<Result> UpdateMyProfileAsync(int userId, string name, string? phoneNumber, string? newPassword, string? nationalId = null, string? address = null, string? email = null, CancellationToken cancellationToken = default);
        Task<Result> UpdateRoleAsync(int userId, UserRole role, CancellationToken cancellationToken = default);
    }
}
