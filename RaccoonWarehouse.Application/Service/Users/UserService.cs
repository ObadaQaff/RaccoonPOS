using AutoMapper;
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
using System.Threading;
using System.Threading.Tasks;

namespace RaccoonWarehouse.Application.Service.Users
{
    public class UserService : GenericService<User, UserWriteDto, UserReadDto>, IUserService
    {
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

        public override async Task<Result<UserWriteDto>> UpdateAsync(UserWriteDto dto)
        {
            if (!CanManageUsers && _session.CurrentUserId != dto.Id)
                return Result<UserWriteDto>.Fail("You can only update your own profile.");

            if (CanManageUsers)
                return await base.UpdateAsync(dto);

            var profileResult = await UpdateMyProfileAsync(dto.Id, dto.Name, dto.PhoneNumber, dto.Password);
            return profileResult.Success
                ? Result<UserWriteDto>.Ok(dto, profileResult.Message)
                : Result<UserWriteDto>.Fail(profileResult.Message);
        }

        public async Task<Result> UpdateMyProfileAsync(int userId, string name, string? phoneNumber, string? newPassword, CancellationToken cancellationToken = default)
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
        Task<Result> UpdateMyProfileAsync(int userId, string name, string? phoneNumber, string? newPassword, CancellationToken cancellationToken = default);
        Task<Result> UpdateRoleAsync(int userId, UserRole role, CancellationToken cancellationToken = default);
    }
}
