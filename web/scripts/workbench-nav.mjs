const button = (page, name) => page.getByRole('button', { name, exact: true });
export async function openAnalysis(page, tool = '목표 분석') {
    await button(page, '분석').click();
    await page.getByRole('navigation', { name: '분석 도구', exact: true })
        .getByRole('button', { name: tool, exact: true }).click();
}
export async function openAdvancedGoals(page) {
    const section = page.getByText('고급: 경로 제외 제약 및 분석 텍스트', { exact: true });
    if (!await section.evaluate(element => element.parentElement.open)) await section.click();
}
