using System.ComponentModel.DataAnnotations;
using Volo.Abp.Auditing;
using Volo.Abp.Identity;
using Volo.Abp.Validation;

namespace Lion.AbpPro.Users.Dtos
{
    /// <summary>终端删除人员时提交的当前管理员凭证。</summary>
    public class DeleteTerminalUserInput
    {
        /// <summary>当前登录管理员的原始登录密码，仅用于本次验证。</summary>
        [Required, DisableAuditing]
        [DynamicStringLength(typeof(IdentityUserConsts), nameof(IdentityUserConsts.MaxPasswordLength))]
        public string Password { get; set; }
    }
}
