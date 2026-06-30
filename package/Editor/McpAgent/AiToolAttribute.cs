using System;

namespace UnityMcpAgent.Editor
{
    /// <summary>
    /// AI 에이전트에게 노출할 커스텀 C# 도구를 정의하는 어트리뷰트입니다.
    /// 이 어트리뷰트는 public static 메서드에만 적용되어야 합니다.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = false)]
    public sealed class AiToolAttribute : Attribute
    {
        public string Name { get; }
        public string Description { get; }

        /// <summary>
        /// AI 도구를 선언합니다.
        /// </summary>
        /// <param name="description">도구의 역할 및 매개변수에 대한 상세 설명</param>
        /// <param name="customName">도구 이름 (지정하지 않으면 메서드 명을 snake_case로 자동 변환하여 사용)</param>
        public AiToolAttribute(string description, string customName = null)
        {
            Description = description;
            Name = customName;
        }
    }
}
