namespace Mma.Cli.Shared.Templates
{
    public static class Validator
    {
        public const string Template = @"using FluentValidation;

using $SolutionName.Core.Database.Tables;

namespace $SolutionName.Core.Validations
{
    public partial class $EntityNameValidator:AbstractValidator<$EntityNameModifyModel>
    {

        public $EntityNameValidator()
        {
           
        }


    }
}";
    }
}
