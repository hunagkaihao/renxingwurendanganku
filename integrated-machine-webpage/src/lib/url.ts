// 生产包默认通过页面同源的 /api 访问 WMS，开发环境仍可直连本地后端。
const configuredUrl = (process.env.VUE_APP_REMOTE_SERVICE_BASE_URL || '').trim();
const localApiUrl = typeof window === 'undefined'
  ? 'http://127.0.0.1:5000/'
  : `${window.location.protocol}//${window.location.hostname}:5000/`;

const URL = configuredUrl || (process.env.NODE_ENV === 'production' ? '/' : localApiUrl);
export default URL;
