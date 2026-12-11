import axios from 'axios'
import appconst from './appconst'
import Vue from 'vue'
const ajax = axios.create({
    baseURL: appconst.remoteServiceBaseUrl,
    timeout: 30000
});
ajax.interceptors.request.use(function (config) {
    if(!!window.abp.auth.getToken()){
        config.headers.common["Authorization"]="Bearer "+window.abp.auth.getToken();
    }
    config.headers.common[".AspNetCore.Culture"]=window.abp.utils.getCookieValue("Abp.Localization.CultureName");
    config.headers.common["Abp.TenantId"]=window.abp.multiTenancy.getTenantIdCookie();
    // 新版 ABP 使用 __tenant 与 Accept-Language 解析租户、语言。
    const tenantId = window.abp.multiTenancy.getTenantIdCookie();
    if (tenantId) config.headers.common['__tenant'] = tenantId;
    const culture = window.abp.utils.getCookieValue('Abp.Localization.CultureName');
    if (culture) config.headers.common['Accept-Language'] = culture;
    return config;
  }, function (error) {
    
    return Promise.reject(error);
});
let vm=new Vue({});
ajax.interceptors.response.use((respon)=>{    
    return respon
},(error)=>{
    // 终端登录和样品业务页自行展示失败原因；主动取消也不弹出网络异常提示。
    if (axios.isCancel(error) || (error.config && (error.config.terminalLogin || error.config.terminalWorkflow))) return Promise.reject(error);
    if(!!error.response&&!!error.response.data.error&&!!error.response.data.error.message&&error.response.data.error.details){
        vm.$Modal.error({title:error.response.data.error.message,content:error.response.data.error.details})
    }else if(!!error.response&&!!error.response.data.error&&!!error.response.data.error.message){
        vm.$Modal.error({title:window.abp.localization.localize("LoginFailed"),content:error.response.data.error.message})
    }else if(!error.response){
        vm.$Modal.error({ title: '连接失败', content: '无法连接 WMS，请检查服务器或网络。' });
    }
    setTimeout(()=>{
       vm.$Message.destroy();
    },1000);
    return Promise.reject(error);
})
export default ajax;
