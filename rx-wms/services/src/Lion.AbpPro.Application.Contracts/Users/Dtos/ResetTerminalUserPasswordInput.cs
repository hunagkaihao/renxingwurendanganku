using System.ComponentModel.DataAnnotations;
using Volo.Abp.Auditing;
using Volo.Abp.Identity;
using Volo.Abp.Validation;

namespace Lion.AbpPro.Users.Dtos
{
    /// <summary>管理员为指定一体机人员重设密码时提交的凭证。</summary>
    public class ResetTerminalUserPasswordInput
    {
        /// <summary>当前登录管理员的密码，仅用于确认本次操作。</summary>
        [Required, DisableAuditing]
        [DynamicStringLength(typeof(IdentityUserConsts), nameof(IdentityUserConsts.MaxPasswordLength))]
        public string AdministratorPassword { get; set; }

        /// <summary>目标账号的新密码，由 WMS Identity 按密码策略校验。</summary>
        [Required, DisableAuditing]
        [DynamicStringLength(typeof(IdentityUserConsts), nameof(IdentityUserConsts.MaxPasswordLength))]
        public string NewPassword { get; set; }
    }
}
