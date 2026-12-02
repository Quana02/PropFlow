// Diagnostics are public CI artifacts; never include fixture credentials or JWTs.
exports.redactDiagnostic=function(value,secrets=[]){
 let text=String(value);
 for(const secret of secrets)if(typeof secret==='string'&&secret.length>0)text=text.replaceAll(secret,'<REDACTED>');
 return text.replace(/\bBearer\s+[A-Za-z0-9._~+/=-]+/gi,'Bearer <REDACTED>')
  .replace(/\beyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\b/g,'<REDACTED>');
};
