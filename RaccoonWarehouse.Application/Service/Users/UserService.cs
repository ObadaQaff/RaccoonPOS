using AutoMapper;
using RaccoonWarehouse.Application.Service.Generic;
using RaccoonWarehouse.Core.Common;
using RaccoonWarehouse.Core.Interface;
using RaccoonWarehouse.Data;
using RaccoonWarehouse.Data.Repository;
using RaccoonWarehouse.Domain.Enums;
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

        public UserService(ApplicationDbContext context, IUOW uow, IMapper mapper) : base(context, uow, mapper)
        {
            _uow = uow;
            _mapper = mapper;
        }

        public async Task<Result> UpdateRoleAsync(int userId, UserRole role, CancellationToken cancellationToken = default)
        {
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
        Task<Result> UpdateRoleAsync(int userId, UserRole role, CancellationToken cancellationToken = default);
    }
}
