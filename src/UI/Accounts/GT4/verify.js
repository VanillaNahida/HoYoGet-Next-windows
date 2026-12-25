/**
 * 极验 v4 桥接：由 Kotlin 侧在页面加载完成后调用
 *   startGt4Verify(captchaId, riskType, sessionId)
 * 结果通过 window.HoYoGetNext 的 JavascriptInterface 回传。
 */
function startGt4Verify(captchaId, riskType, sessionId) {
  initGeetest4(
    {
      captchaId: captchaId,
      protocol: "https://",
      product: "bind",
      riskType: riskType,
      userInfo: JSON.stringify({ session_id: sessionId }),
      onError: function () { window.HoYoGetNext.onVerifyError(); }
    },
    function (captcha) {
      captcha
        .onReady(function () {
          captcha.showCaptcha();
          window.HoYoGetNext.onVerifyShown();
        })
        .onSuccess(function () {
          var validate = captcha.getValidate();
          if (window.HoYoGetNext) window.HoYoGetNext.onVerifySuccess(JSON.stringify(validate));
        })
        .onError(function (err) {
          if (window.HoYoGetNext) window.HoYoGetNext.onVerifyError(JSON.stringify(err || {}));
        })
        .onClose(function () {
          if (window.HoYoGetNext) window.HoYoGetNext.onVerifyClose();
        });
    }
  );
}
