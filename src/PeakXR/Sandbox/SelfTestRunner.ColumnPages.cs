using System.Collections;
using System.Collections.Generic;
using PeakXR.Core;
using PeakXR.UI.Guide;
using PeakXR.UI.Settings;
using UnityEngine;
using UnityEngine.UI;

namespace PeakXR.Sandbox;

internal sealed partial class SelfTestRunner
{
    /// <summary>
    /// vr.223b (#402 F56): the VR tab's single-column fallback (a forced start that is not rendering, or a window the
    /// grid cannot lay out) with the Guide's demos listed, paged through to its last page. The step fills each page the
    /// way <c>ShowSettingsPatch</c> fills the fallback (<see cref="VRTabGrid.FallbackRows"/>,
    /// <see cref="VRTab.BuildRows"/>, <c>ShowSettingsPatch.Spawn</c>), since a VR run shows the grid, and judges every
    /// row's drawn bottom inside the window (<c>m_settingsContentParent</c>, a bare VerticalLayoutGroup that hangs
    /// extra rows below it), the Next button by name. At least two pages, else setup. Red when a page that does not
    /// hold the demos' Expand row repeats it without giving up a row for it (<c>VRTab.OnePage</c> paging by
    /// <c>PageRows</c> while the demos are listed): Next is pushed one row under the window. The grid is filled again
    /// after.
    /// </summary>
    IEnumerator VRTabColumnPagesStep()
    {
        yield return OpenVRTab();
        if (!stepOk)
            yield break;
        var menu = vrTabMenu;
        var content = menu != null ? menu.m_settingsContentParent as RectTransform : null;
        if (content == null)
        {
            Fail("no settings window");
            yield break;
        }
        if (!GuideRows.Shown)
        {
            stepSkip = "the VR Guide is not on the VR tab";
            yield break;
        }
        bool wasExpanded = GuideRows.Expanded;
        var fails = new List<string>();
        var notes = new List<string>();
        int pages = 0;
        try
        {
            if (!wasExpanded)
                ToggleExpand();
            for (int page = 0; page < 30; page++)
            {
                var rows = FillColumnPage(menu, page);
                yield return null;
                yield return null;
                Canvas.ForceUpdateCanvases();
                LayoutRebuilder.ForceRebuildLayoutImmediate(content);
                pages = page + 1;
                GuideRow next = null;
                foreach (var row in rows)
                    if (row is GuideRow { Action: GuideAction.PageNext } g)
                        next = g;
                float bottom = content.rect.yMin;
                float lowest = float.MaxValue;
                string lowestName = null;
                foreach (var cell in UISettingsFeature.CellsRef(menu))
                {
                    if (cell == null)
                        continue;
                    float y = CellBottom(content, (RectTransform)cell.transform);
                    if (y < lowest)
                    {
                        lowest = y;
                        lowestName = cell.name;
                    }
                }
                notes.Add(
                    F(
                        $"p{page + 1}: {rows.Count} rows of {VRTab.PageRows}, lowest {lowest - bottom:0} px over the window's bottom"
                    )
                );
                float nextOver =
                    next != null && next.Cell != null
                        ? CellBottom(content, (RectTransform)next.Cell.transform) - bottom
                        : float.MaxValue;
                if (nextOver < -1f)
                    fails.Add(
                        F(
                            $"page {page + 1}: the Next button hangs {-nextOver:0} px under the window ({rows.Count} rows, {VRTab.PageRows} a page)"
                        )
                    );
                else if (lowest - bottom < -1f)
                    fails.Add(
                        F(
                            $"page {page + 1}: row '{lowestName}' hangs {bottom - lowest:0} px under the window"
                        )
                    );
                if (next == null)
                    break;
            }
        }
        finally
        {
            if (GuideRows.Expanded != wasExpanded)
                ToggleExpand();
            VRTab.Page = 0;
            GuideRows.Rebuild();
        }
        if (pages < 2)
            fails.Add(
                $"setup: the column with the demos listed held one page, so no page repeats the Expand row"
            );
        Conclude(fails, notes);
    }

    /// <summary>A click on the Guide's Expand row: lists or folds the demos and fills the tab again.</summary>
    static void ToggleExpand()
    {
        using var expand = new GuideRow(GuideAction.Expand, GuideTopic.Count, "", "");
        GuideRows.Click(expand);
    }

    /// <summary>The fallback's fill of page <paramref name="page"/>, as <c>ShowSettingsPatch</c> does it after the
    /// game's ShowSettings cleared its cells (A/SharedSettingsMenu.cs:39-50); returns the rows filled.</summary>
    static List<Zorro.Settings.Setting> FillColumnPage(SharedSettingsMenu menu, int page)
    {
        VRTabGrid.Clear(menu);
        var cells = UISettingsFeature.CellsRef(menu);
        foreach (var cell in cells)
            if (cell != null)
                Destroy(cell.gameObject);
        cells.Clear();
        VRTab.PageRows = VRTabGrid.FallbackRows(menu);
        VRTab.Refilling = true;
        VRTab.Page = page;
        var rows = VRTab.BuildRows();
        bool first = true;
        foreach (var setting in rows)
            ShowSettingsPatch.Spawn(menu, setting, ref first);
        return rows;
    }

    /// <summary>The lowest drawn corner of <paramref name="cell"/> in <paramref name="content"/>'s space.</summary>
    float CellBottom(RectTransform content, RectTransform cell)
    {
        cell.GetWorldCorners(edgeCorners);
        float y = float.MaxValue;
        foreach (var corner in edgeCorners)
            y = Mathf.Min(y, content.InverseTransformPoint(corner).y);
        return y;
    }
}
