using System.Text;

using Mma.Cli.Shared.Builders;

namespace Mma.Cli.Shared.Templates.Mappster
{
    public static class Service
    {
        public static string Template => Render(EntityCodeGenOptions.Default);

        public static string Render(EntityCodeGenOptions options)
        {
            var sb = new StringBuilder();
            sb.Append(Header);
            if (options.GetAll) sb.Append(AllMethod);
            if (options.Select) sb.Append(SelectMethod);
            if (options.Find) sb.Append(FindMethods);
            if (options.Add) sb.Append(AddMethod);
            if (options.Update) sb.Append(UpdateMethod);
            if (options.Delete) sb.Append(DeleteMethod);
            sb.Append(Footer);
            return sb.ToString();
        }

        private const string Header = @"using $SolutionName.Core.Database.Tables;
using Mma.Core.Models;
using $SolutionName.EntityFramework;
using ApplicationDbContext = $SolutionName.EntityFramework.ApplicationDbContext;
using Mma.Caching;
using Mma.Core.Consts;

using Mapster;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Dynamic.Core;
using System.Linq.Expressions;
using System.Threading.Tasks;

namespace $SolutionName.Services
{


    public class $EntityNameService
    {
		private readonly ApplicationDbContext _context;
        private readonly ILogger<$EntityNameService> _logger;
        private readonly ICacheService _cacheService;

        private readonly string CACHING_PREFIX = ""$EntityName:"";

        public $EntityNameService(ApplicationDbContext context, ILogger<$EntityNameService> logger, ICacheService cacheService)
        {
            _context = context;
            _logger = logger;
            _cacheService = cacheService;
        }
";

        private const string AllMethod = @"

        public async Task<ResultViewModel<List<$EntityNameReadModel>>> All(QueryViewModel query)
        {
			var cacheKey = $""{CACHING_PREFIX}all:{query.PageNumber}:{query.PageSize}:{query.ShowAll}:{query.Order}:{query.Filter}"";
            try
            {
                var cached = _cacheService.Get<ResultViewModel<List<$EntityNameReadModel>>>(cacheKey);

                if (cached != null)
                {
                    return cached;
                }


                var data = query.ShowAll ?
                        _context.$EntitySetName.IgnoreQueryFilters().AsQueryable() :
                        _context.$EntitySetName.AsQueryable();
                if (!string.IsNullOrEmpty(query.Filter))
                {
                    data = data.Where(query.Filter);
                }

                query.Order = string.IsNullOrEmpty(query.Order) ? ""Id Desc"" : query.Order;
                data = data.OrderBy(query.Order);

                var page = query.PageNumber <= 0 ? data :
                           data.Skip((query.PageNumber - 1) * query.PageSize)
                           .Take(query.PageSize);

                var count = await data.CountAsync();
                var list = await page.ToListAsync();

                var result = new ResultViewModel<List<$EntityNameReadModel>>
                {
                    IsSuccess = true,
                    StatusCode = 200,
                    Messages = { ResourcesKeys.DATA_LOAD_SUCCESS },
                    Total = count,
                    PageSize = query.PageSize,
                    PageNumber = query.PageNumber,
                    Filter = query.Filter,
                    Data = list.Adapt<List<$EntityNameReadModel>>()
                };

                _cacheService.Set(cacheKey, result);

                return result;
            }
            catch (Exception ex)
            {

                _logger.LogError(ex, ""An error occurred in $EntityNameService."");
                return new ResultViewModel<List<$EntityNameReadModel>>
                {
                    IsSuccess = false,
                    StatusCode = 500,
                    Messages = { ResourcesKeys.DATA_READ_ERROR },
                    Filter = query.Filter,
                    PageNumber = query.PageNumber,
                    PageSize = query.PageSize,
                };
            }
        }
";

        private const string SelectMethod = @"
        public async Task<ResultViewModel<List<dynamic>>> Select(QueryViewModel query)
{
	var cacheKey = $""{CACHING_PREFIX}-select{query.GetHashCode()}"";
	try
	{
		var cached = _cacheService.Get<ResultViewModel<List<dynamic>>>(cacheKey);

		if (cached != null)
		{
			return cached;
		}


		var data = query.ShowAll ?
				_context.$EntitySetName.IgnoreQueryFilters().AsQueryable() :
				_context.$EntitySetName.AsQueryable();
		if (!string.IsNullOrEmpty(query.Filter))
		{
			data = data.Where(query.Filter);
		}

		query.Order = string.IsNullOrEmpty(query.Order) ? ""CreatedDate Desc"" : query.Order;
		data = data.OrderBy(query.Order);

		var page = query.PageNumber <= 0 ? data :
				   data.Skip((query.PageNumber - 1) * query.PageSize)
				   .Take(query.PageSize);

		var count = await data.CountAsync();
		var list = await page.Select($""new({query.Fields})"").ToDynamicListAsync();

		var result = new ResultViewModel<List<dynamic>>
		{
			IsSuccess = true,
			StatusCode = 200,
			Messages = { ResourcesKeys.DATA_LOAD_SUCCESS },
			Total = count,
			PageSize = query.PageSize,
			PageNumber = query.PageNumber,
			Filter = query.Filter,
			Data = list
		};

		_cacheService.Set(cacheKey, result);

		return result;
	}
	catch (Exception ex)
	{

		_logger.LogError(ex, ""An error occurred in $EntityNameService."");
		return new()
		{
			IsSuccess = false,
			StatusCode = 500,
			Messages = { ResourcesKeys.DATA_READ_ERROR },
			Filter = query.Filter,
			PageNumber = query.PageNumber,
			PageSize = query.PageSize,
		};
	}
}
";

        private const string FindMethods = @"
        public async Task<ResultViewModel<$EntityNameModifyModel>> Find(Expression<Func<$EntityName, bool>> predicate)
        {
			var cacheKey = $""{CACHING_PREFIX}{predicate.Body.GetHashCode()}"";
            try
            {
                var cached = _cacheService.Get<ResultViewModel<$EntityNameModifyModel>>(cacheKey);

                if (cached != null)
                {
                    return cached;
                }

                var data = await _context.$EntitySetName.SingleOrDefaultAsync(predicate);
                var result = new ResultViewModel<$EntityNameModifyModel>
                {
                    IsSuccess = true,
                    StatusCode = 200,
                    Messages = { ResourcesKeys.DATA_LOAD_SUCCESS },
                    Data = data.Adapt<$EntityNameModifyModel>()
                };

                _cacheService.Set(cacheKey, result);

                return result;
            }
            catch (Exception ex)
            {

                _logger.LogError(ex, ""An error occurred in $EntityNameService."");
                return new ResultViewModel<$EntityNameModifyModel>
                {
                    IsSuccess = false,
                    StatusCode = 500,
                    Messages = { ResourcesKeys.DATA_LOAD_ERROR  },
                };
            }
        }
        public async Task<ResultViewModel<$EntityNameModifyModel>> Find($PK id)
        {
			var cacheKey = $""{CACHING_PREFIX}{id.GetHashCode()}"";
            try
            {

                var cached = _cacheService.Get<ResultViewModel<$EntityNameModifyModel>>(cacheKey);

                if (cached != null)
                {
                    return cached;
                }

                var data = await _context.$EntitySetName.FindAsync(id);
                var result = new ResultViewModel<$EntityNameModifyModel>
                {
                    IsSuccess = true,
                    StatusCode = 200,
                    Messages = { ResourcesKeys.DATA_LOAD_SUCCESS },
                    Data = data.Adapt<$EntityNameModifyModel>()
                };

                _cacheService.Set(cacheKey, result);

                return result;
            }
            catch (Exception ex)
            {

                _logger.LogError(ex, ""An error occurred in $EntityNameService."");
                return new ResultViewModel<$EntityNameModifyModel>
                {
                    IsSuccess = false,
                    StatusCode = 500,
                    Messages = {  ResourcesKeys.DATA_LOAD_ERROR },
                };
            }
        }
";

        private const string AddMethod = @"

        public async Task<AcknowledgeViewModel> Add($EntityNameModifyModel dto)
        {
            try
            {
                var $EntityVarName = new $EntityName(dto);
                var entity = await _context.$EntitySetName.AddAsync($EntityVarName);
                _ = await _context.SaveChangesAsync();

                _cacheService.Clear($""{CACHING_PREFIX}*"");
                return new ()
                {

                    IsSuccess = true,
                    StatusCode = 200,
                    Messages = { ResourcesKeys.DATA_SAVE_SUCCESS },
                };

            }
            catch (Exception ex)
            {

                _logger.LogError(ex, ""An error occurred in $EntityNameService."");
                return new ()
                {
                    IsSuccess = false,
                    StatusCode = 500,
                    Messages = { ResourcesKeys.DATA_SAVE_ERROR },
                };
            }
        }
";

        private const string UpdateMethod = @"
        public async Task<AcknowledgeViewModel> Update($EntityNameModifyModel dto)
        {
            try
            {
                var $EntityVarName = await _context.$EntitySetName.FindAsync(dto.Id);
                if ($EntityVarName == null)
                {
                    var exp = new KeyNotFoundException($""item number {dto.Id} does not Exist"");
                    _logger.LogError(exp.Message, exp);
                    return new AcknowledgeViewModel
                    {
                        IsSuccess = false,
                        StatusCode = 404,
                        Messages = { ResourcesKeys.ITEM_NOT_FOUND },
                    };
                }


                var entity = $EntityVarName.Update(dto);

                _ = await _context.SaveChangesAsync();

                _cacheService.Clear($""{CACHING_PREFIX}*"");

                return new ()
                {
                    IsSuccess = true,
                    StatusCode = 200,
                    Messages = { ResourcesKeys.DATA_MODIFY_SUCCESS }
                };

            }
            catch (Exception ex)
            {

                _logger.LogError(ex, ""An error occurred in $EntityNameService."");
                return new ()
                {
                    IsSuccess = false,
                    StatusCode = 500,
                    Messages = { ResourcesKeys.DATA_SAVE_ERROR },
                };
            }
        }
";

        private const string DeleteMethod = @"
        public async Task<AcknowledgeViewModel> Delete($PK id)
        {
            try
            {
                var $EntityVarName = await _context.$EntitySetName.FindAsync(id);
                if ($EntityVarName == null)
                {
                    var exp = new KeyNotFoundException($""item number {id} does not Exist"");
                    _logger.LogError(exp.Message, exp);
                    return new AcknowledgeViewModel
                    {
                        IsSuccess = false,
                        StatusCode = 404,
                        Messages = { ResourcesKeys.ITEM_NOT_FOUND },
                    };
                }
                var entity = $EntityVarName.Delete();
                _context.Entry(entity).State = EntityState.Deleted;
                _ = await _context.SaveChangesAsync();

                _cacheService.Clear($""{CACHING_PREFIX}*"");

                return new ()
                {
                    IsSuccess = true,
                    StatusCode = 200,
                    Messages = { ResourcesKeys.DATA_REMOVE_SUCCESS }
                };

            }
            catch (Exception ex)
            {

                _logger.LogError(ex, ""An error occurred in $EntityNameService."");
                return new ()
                {
                    IsSuccess = false,
                    StatusCode = 500,
                    Messages = { ResourcesKeys.DATA_REMOVE_ERROR },
                };
            }
        }
";

        private const string Footer = @"

    }
}";
    }
}
