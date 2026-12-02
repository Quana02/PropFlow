const assert=require('node:assert/strict'),test=require('node:test');
const {redactDiagnostic}=require('./e2e-diagnostics.cjs');
test('public failure diagnostics preserve the failing step and hide credentials',()=>{
 const token='eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiJmaXh0dXJlIn0.signature';
 const secret='Fixture!$[abc]9';
 const message=`UI timeout (admin): #upload\nAuthorization: Bearer ${token}\n${secret}\n${secret}\nat verify:84`;
 const output=redactDiagnostic(message,[secret]);
 assert.ok(output.includes('UI timeout (admin): #upload'));assert.ok(output.includes('at verify:84'));
 assert.ok(!output.includes(token));assert.ok(!output.includes(secret));
 assert.equal((output.match(/<REDACTED>/g)||[]).length,3);
});
test('JWTs without a Bearer prefix are redacted; benign error codes remain',()=>{
 assert.equal(redactDiagnostic('503 eyJabc.payload.signature 409'), '503 <REDACTED> 409');
 assert.equal(redactDiagnostic('UI timeout',[]),'UI timeout');
});
