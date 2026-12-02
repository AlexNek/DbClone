using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DbClone.Application.Interchange;
using DbClone.Application.Relationship;
using DbClone.UI.Models.CatalogGraph;
using DbClone.UI.Services;
using DbClone.UI.Services.GraphLayout;
using DbClone.UI.Services.Relationship;

using FluentAssertions;

namespace UI.Tests.CatalogGraph;

/// <summary>
/// Locks the document's contract: it is complete, it is self-contained, no catalog string becomes
/// markup, and the same catalog produces the same bytes twice.
/// </summary>
public sealed class CatalogGraphHtmlRendererTests
{
    private static readonly DateTimeOffset Moment = new(2026, 11, 10, 16, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_document_needs_nothing_from_outside_itself()
    {
        // Arrange
        var html = SmallCatalog().Document;

        // Assert
        html.Should().StartWith("<!DOCTYPE html>");
        html.Should().NotContain("http://").And.NotContain("https://");
        html.Should().NotContain(" src=").And.NotContain("<link").And.NotContain("@import");
        html.Should().Contain("<style>").And.Contain("<svg");
        Count(html, "<style").Should().Be(1);
        Count(html, "<script").Should().Be(2);
        Count(html, "type=\"application/json\"").Should().Be(1);
    }

    [Fact]
    public void A_table_name_that_looks_like_markup_stays_text()
    {
        // Arrange
        var hostile = "</script><img src=x onerror=\"alert(1)\">";
        var fixture = CatalogGraphFixture.Create()
            .Table("public", "orders")
            .Table("public", hostile)
            .Edge(CatalogGraphFixture.TableId("public", hostile), CatalogGraphFixture.TableId("public", "orders"));
        var rendered = SmallCatalog(fixture);

        // Assert
        rendered.Document.Should().NotContain("</script><img");
        rendered.Document.Should().Contain("&lt;/script&gt;");
        rendered.Island.Should().NotContain("<").And.NotContain(">");
        JsonDocument.Parse(rendered.Island).RootElement.GetProperty("nodes").GetArrayLength().Should().Be(2);
    }

    [Fact]
    public void Every_node_and_every_edge_is_drawn_exactly_once()
    {
        // Arrange
        var rendered = SmallCatalog();

        // Assert
        for (var node = 0; node < rendered.Model.Nodes.Count; node++)
        {
            Count(rendered.Document, $"data-n=\"{node}\"").Should().Be(1);
        }

        for (var edge = 0; edge < rendered.Model.Edges.Count; edge++)
        {
            Count(rendered.Document, $"<path class=\"edge\" data-e=\"{edge}\"").Should().Be(1);
            Count(rendered.Document, $"<tr data-e=\"{edge}\"").Should().Be(1);
        }
    }

    [Fact]
    public void The_register_prints_every_constraint_in_full()
    {
        // Arrange
        var rendered = Render(Chain(70));

        // Assert
        rendered.Document.Should().Contain("<th>constraint</th>").And.Contain("<th>on delete</th>")
            .And.Contain("<th>rule</th>");
        Count(rendered.Document, "<tr data-e=").Should().Be(rendered.Model.Edges.Count);
        rendered.Document.Should().Contain("customer_id → id");
        rendered.Document.Should().Contain("cascade");
    }

    [Fact]
    public void A_withheld_label_is_still_in_the_document_and_reveals_on_hover_or_selection()
    {
        // Arrange
        var rendered = Render(Chain(70));

        // Assert
        rendered.Document.Should().Contain("class=\"elabel quiet\"");
        rendered.Document.Should().Contain("path.edge:not(.off).hot+text.elabel");
        rendered.Document.Should().Contain("path.edge.pick:not(.off):hover+text.elabel");
        Count(rendered.Document, "class=\"elabel").Should().Be(rendered.Model.Edges.Count);
    }

    [Fact]
    public void A_selected_constraint_prints_no_wider_than_the_gap_it_was_drawn_to_keep()
    {
        // Selecting a table turns its arrows blue, and that is all it may do: a stroke drawn wider than
        // the stylesheet's own width eats the white space the geometry promises between the closest pair
        // of centerlines the validator admits, so two constraints joining one pair read as one thick line
        // — the second constraint disappears exactly when the reader asked for it (D4).
        var document = Render(Chain(70)).Document;

        var plain = StrokeWidth(document, ".edge");
        var hot = StrokeWidth(document, ".edge.hot");

        hot.Should().BeLessThanOrEqualTo(plain, "selection states a colour, never a wider stroke");
        (GraphGeometryContract.MinimumCenterlineDistance - hot).Should().BeGreaterThanOrEqualTo(
            GraphGeometryContract.MinimumVisibleStrokeGap,
            "two selected arrows at the closest admissible distance would print as one line");
    }

    [Fact]
    public void A_cluster_switched_off_takes_its_supernode_with_it()
    {
        // Arrange
        var rendered = Render(Ring(9));

        // Assert — a table is claimed by one chip per axis and each axis filters on its own, so a schema
        // the reader switches off hides the grouped tables it also claims, and the box drawn over a
        // collapsed group goes with its members instead of naming tables that are no longer on screen.
        rendered.Document.Should().Contain("axisOn(claims, \"Schema\")")
            .And.Contain("axisOn(claims, \"CyclicGroup\")")
            .And.Contain("axisOn(claims, \"Unconnected\")");
        rendered.Document.Should().Contain(".super.off");
    }

    [Fact]
    public void The_picture_opens_on_itself_rather_than_on_the_canvas_corner()
    {
        // Arrange
        var rendered = Render(Chain(12));

        // Assert — the stage takes the height the window has left instead of a guessed offset, and both
        // the opening view and "100%" centre the visible cards in it rather than moving the canvas
        // origin into the stage's corner.
        rendered.Document.Should().Contain("function placeContent(wanted)");
        rendered.Document.Should().NotContain("calc(100vh");

        // The place is taken again once the document has been laid out and on every resize, and a stage
        // that measured nothing refuses the placement: a camera read before the layout landed made every
        // axis look too wide for the stage and parked a picture that fits in its corner, beside blank
        // stage. No caller can reach that state now, because the refusal is inside placeContent itself.
        rendered.Document.Should().Contain("if (stage.width <= 0 || stage.height <= 0) return false;")
            .And.Contain("window.addEventListener(\"load\", placeOnce, { once: true });")
            .And.Contain("window.addEventListener(\"resize\", placeOnce);")
            .And.Contain("new ResizeObserver(placeOnce)");

        // Placing means the scale and the pan both, whatever the picture's size: the document used to
        // retake the place only while the picture fitted the stage, so a large catalog kept the canvas
        // origin as its place — the picture drawn from x0/y0 with the stage's blank white beside it.
        rendered.Document.Should().Contain("if (taken) return;")
            .And.NotContain("if ((box.right - box.left) * scale > stage.width) return;");

        // The camera belongs to the reader once they take it: a drag, a wheel or a zoom button ends the
        // document's own placing, so the picture is never re-arranged under a reader who has chosen
        // where to look. "Fit" and "100%" are the two buttons that state a place of their own.
        rendered.Document.Should().Contain("taken = true;").And.Contain("var taken = false;")
            .And.Contain("if (action === \"fit\") { taken = true; fit(); }")
            .And.Contain("if (action === \"reset\") { taken = true; placeContent(1); }");

        // A picture larger than the stage is aligned to its own top-left corner instead of centred, so
        // "100%" lands on the first tables rather than on the middle of the canvas.
        rendered.Document.Should().Contain("width <= stage.width")
            .And.Contain("height <= stage.height");
    }

    [Fact]
    public void The_picture_fills_the_stage_rather_than_the_canvas()
    {
        // The reader's report: four table cards sliced at a straight vertical line with untouched white
        // beyond it. The svg is the one box the browser clips to, so sizing it to the layout canvas made
        // its own edge a cut — the camera centres and pans in the stage, and a picture moved past the
        // canvas width painted nothing at all.
        var rendered = Render(Chain(12));

        // Assert — the element fills the stage and names no size of its own.
        rendered.Document.Should().Contain("#pic{position:absolute;top:0;left:0;width:100%;height:100%;");
        rendered.Document.Should().Contain("<svg id=\"pic\" role=\"img\"")
            .And.NotContain("<svg id=\"pic\" width=");
    }

    [Fact]
    public void A_picture_drawn_again_opens_where_the_reader_left_the_one_it_replaces()
    {
        // The reader's report: switching a cluster off threw the picture back to its opening position,
        // so the table being looked at was lost to a filter that says nothing about where the reader is.
        // The camera is stated by the document, carried by the viewer into the address it serves next,
        // and applied on open instead of placing the picture at its own size.
        var rendered = Render(Chain(12));

        // Assert
        rendered.Document.Should().Contain("window.dbcloneCamera = function ()");
        rendered.Document.Should().Contain("function openingCamera()");
        rendered.Document.Should().Contain("if (opening) {").And.Contain("applyCamera(opening);");
        rendered.Document.Should().NotContain("else placeContent(1);");

        // A place carried from the picture a chip replaces is not this picture's place: a selection is
        // drawn from another arrangement, so a pan that now shows no card at all is refused like an
        // unreadable camera, and the picture is placed at the zoom it kept.
        rendered.Document.Should().Contain("if (!onStage()) placeContent(scale);");
    }

    [Fact]
    public void A_table_can_be_carried_by_hand_and_put_back()
    {
        // Where a card stands is the reader's judgement before it is the layout's: a table the
        // arrangement put far from the table it belongs to is the reader's to move, and moving it is
        // not something a heuristic can be argued out of. A press on a card carries that card instead
        // of the picture, and the arrows that join it are drawn again from box to box — a route turned
        // in a corridor of the layout means nothing once the card it was turned for has gone elsewhere.
        var rendered = Render(Chain(12));

        // Assert — a press on a card moves the card, a press on anything else still moves the picture.
        // The transform write names the held card because feature 16 moved it inside the hand's loop
        // (plan §7's single authorised substitution); it still states that a pressed card gains a
        // translate.
        rendered.Document.Should()
            .Contain("moving = event.target.closest ? event.target.closest(\"#viewport .node\") : null;")
            .And.Contain("carried.set(index, far);")
            .And.Contain("held.setAttribute(\"transform\", \"translate(\" + drawable(far.x) + \",\" + drawable(far.y) + \")\");")
            .And.Contain("function reflow(index)");

        // A ring a table draws to itself has no second box to be routed between, so it is carried by
        // the distance the card went instead of standing around the place the card has left.
        rendered.Document.Should().Contain("function shiftLoops(index, far)")
            .And.Contain("shiftLoops(index, { x: 0, y: 0 });");

        // Putting it back is the same gesture twice, and the line it goes back to is the one the routing
        // served, because the script has already overwritten the line on the page.
        rendered.Document.Should().Contain("function release(index)")
            .And.Contain("carried.delete(index);")
            .And.Contain("if (!carried.has(index)) return;")
            .And.Contain("var path = routed.get(edgeIndex);");

        // The bar and the pointer both say a card is a thing you may take hold of.
        rendered.Document.Should().Contain("drag a table to move it");
        rendered.Document.Should().Contain(".node{cursor:move}");
    }

    [Fact]
    public void A_card_flips_in_and_out_of_the_pick_with_ctrl()
    {
        // Feature 16 D1: Ctrl+click tests the membership as it stands and adds the card or removes it —
        // a flip-flop, never a clear-and-re-add — and the test sits inside the card branch, so a
        // modifier held over a group's box, an arrow or the empty ground changes nothing there.
        // The two statements bracketing that branch anchor the slice, because Between finds each
        // anchor forward from the opening and excludes both; unbounded, the first event.ctrlKey in the
        // script is the press handler's own read and the assertion would answer nothing. The press
        // claims for a plain finger and claims nothing while the key is held, and the held press still
        // resolves the hand through membership — the key suppresses the claim, never the hand.
        var rendered = Render(Chain(12));
        var document = rendered.Document;

        // Assert — the card branch reads the modifier and reaches the toggle and the claim.
        Between(document, "closest(\".node\")", "closest(\".edge\")")
            .Should().Contain("event.ctrlKey").And.Contain("event.metaKey")
            .And.Contain("togglePick(").And.Contain("claimPick(hit)");

        // Assert — inside the click listener no modifier is read before the card is resolved:
        // hoisted ahead of the resolutions, the branch would delete the three shipped gestures.
        var click = Between(document, "svg.addEventListener(\"click\"", "svg.addEventListener(\"keydown\"");
        click.IndexOf("closest(\".node\")").Should().BeGreaterThan(-1);
        click.IndexOf("event.ctrlKey").Should().BeGreaterThan(click.IndexOf("closest(\".node\")"));

        // Assert — the flip both ways, and the write lands before the focus, not after.
        var toggle = Between(document, "function togglePick(index)", "function toggleGroup");
        toggle.Should().Contain("picked.has(index)").And.Contain("picked.delete(index)")
            .And.Contain("picked.add(index)");
        toggle.IndexOf("paintPick();").Should().BeLessThan(toggle.IndexOf("focusNode(index);"));

        // Assert — focus writes no pick, and claimPick owns the single-card claim the press now makes.
        Between(document, "function focusNode(index)", "// The pick:")
            .Should().NotContain("picked").And.NotContain("claimPick(");
        Between(document, "function pressTargets", "svg.addEventListener(\"pointerdown\"")
            .Should().Contain("event.ctrlKey").And.Contain("claimPick(index)")
            .And.Contain("return [index];");
    }

    [Fact]
    public void A_pick_of_one_is_put_down_like_a_selection()
    {
        // Feature 16 D1: the gesture that drops the set's last member leaves nothing lit — the same
        // putting-down the click on empty ground performs. The pick is released at that fall-through
        // statement and not inside clearSelection(), because the register path reaches that function
        // too and has to leave the pick standing.
        var rendered = Render(Chain(12));
        var document = rendered.Document;

        // Assert — an emptied set reaches the shipped clearing, after the rings are taken off.
        var toggle = Between(document, "function togglePick(index)", "function toggleGroup");
        toggle.Should().Contain("picked.size === 0").And.Contain("clearSelection()");
        toggle.IndexOf("paintPick();").Should().BeLessThan(toggle.IndexOf("clearSelection()"));

        // Assert — the empty-ground branch lets go of the pick beside the selection it already drops.
        var click = Between(document, "svg.addEventListener(\"click\"", "svg.addEventListener(\"keydown\"");
        click.IndexOf("picked.clear();").Should().BeGreaterThan(-1);
        click.IndexOf("picked.clear();").Should().BeLessThan(click.IndexOf("clearSelection();"));

        // Assert — and the shared clearing itself stays exactly what it was: no pick inside it.
        Between(document, "function clearSelection()", "function highlightEdge")
            .Should().NotContain("picked");
    }

    [Fact]
    public void A_rectangle_selects_the_cards_it_covers()
    {
        // Feature 16 D2: a press with Shift over ground that holds no card, no collapsed group's box
        // and no arrow draws the band instead of panning; the release claims what the rectangle
        // covers, and nothing while it never passed the four pixels the click reads — the release is
        // gated on the shipped counter, no flag exists. Covered means shown and not hidden, the pair,
        // because a folded card answers the box lookup like a drawn one, and the pointer comes back
        // through the camera, so a band at Fit and a band at 4x claim the same cards.
        var rendered = Render(Chain(12));
        var document = rendered.Document;

        // Assert — the press guard is the key plus the three selectors the shipped press lacks.
        var press = Between(document, "svg.addEventListener(\"pointerdown\"", "svg.addEventListener(\"pointermove\"");
        press.Should().Contain("banding = !moving && event.shiftKey")
            .And.Contain("closest(\"[data-g]\")").And.Contain("closest(\".edge\")");

        // Assert — the conversion is the camera's own arithmetic.
        Between(document, "function canvasPoint", "function pickWithin")
            .Should().Contain("- shiftX").And.Contain("- shiftY").And.Contain("/ scale");

        // Assert — the claim tests boxes, filters on the pair, and replaces the set.
        var pick = Between(document, "function pickWithin", "svg.addEventListener(\"pointerdown\"");
        pick.Should().Contain("cardBox(").And.Contain("shown(element2)").And.Contain("\"hidden\"")
            .And.Contain("picked.clear();");

        // Assert — under the threshold the release names no pick at all, and only a completed pointerup
        // claims: the bound pointercancel sheds the band and the classes but writes nothing (W21).
        var stop = Between(document, "function stopDrag", "svg.addEventListener(\"pointerup\"");
        stop.Should().Contain("event.type === \"pointerup\"")
            .And.Contain("travelled > 4").And.Contain("pickWithin(");
    }

    [Fact]
    public void The_band_is_the_page_s_own_element()
    {
        // Feature 16 D3: the marquee is built in the viewport's own namespace, by reference — the
        // served document ships no address and the fact at the top of this file says so — and never
        // through the element() helper, which would create an HTML element that draws no SVG geometry
        // and assign a className an SVG element keeps read-only under this script's strict mode. No
        // writer emits the band: the rectangle is born on the first move and gone at the release, so
        // the built document names it in the stylesheet and nowhere in the markup.
        var rendered = Render(Chain(12));

        // Assert — namespace by reference, attributes only, not the helper.
        Between(rendered.Document, "if (banding) {", "if (moving) {")
            .Should().Contain("createElementNS(view.namespaceURI, \"rect\")")
            .And.Contain("setAttribute(\"class\", \"marquee\")")
            .And.NotContain("element(\"rect\"");

        // Assert — the page as served carries no band markup.
        rendered.Document.Should().NotContain("<rect class=\"marquee\"");
    }

    [Fact]
    public void A_group_drag_moves_every_picked_card_before_any_arrow_is_drawn()
    {
        // Feature 16 D4: the hand travels in two loops — every card gains its place first, then the
        // arrows are drawn — because a line painted between a card that moved and one that stayed
        // reads as a tear in the picture. A press on a card outside the pick is still today's
        // one-card gesture: the hand resolves to that card alone.
        var rendered = Render(Chain(12));
        var document = rendered.Document;

        // Assert — no reflow before the last transform is written, and both walk the hand.
        var move = Between(document, "if (moving) {", "shiftX += stepX");
        move.LastIndexOf("setAttribute(\"transform\"").Should().BeGreaterThan(-1);
        move.LastIndexOf("setAttribute(\"transform\"").Should().BeLessThan(move.IndexOf("reflow(index);"));
        move.IndexOf("carried.set(index, far);").Should().BeLessThan(move.IndexOf("reflow(index);"));
        move.Should().Contain("i < hand.length").And.Contain("j < hand.length");

        // Assert — the unpicked card under the finger is the whole hand.
        Between(document, "function pressTargets", "svg.addEventListener(\"pointerdown\"")
            .Should().Contain("return [index];");
    }

    [Fact]
    public void An_invisible_card_is_never_carried()
    {
        // Feature 16 D4: a pick that holds a card a chip switched off, or a member folded into a
        // collapsed group, drags only what the reader can see — the press-time filter re-applies the
        // shipped shown/hidden pair to every member and not to the pressed card alone. What stays out
        // of the hand keeps its place and returns to it like any other hidden card.
        var rendered = Render(Chain(12));
        var document = rendered.Document;

        // Assert — the pair answers for each member.
        Between(document, "function pressTargets", "svg.addEventListener(\"pointerdown\"")
            .Should().Contain("nodes.forEach").And.Contain("shown(element2)")
            .And.Contain("element2.classList.contains(\"hidden\")");

        // Assert — and the shipped anchor read keeps its own pair exactly as it was.
        document.Should().Contain(
            "if (moving && (!shown(moving) || moving.classList.contains(\"hidden\"))) moving = null;");
    }

    [Fact]
    public void A_group_is_put_back_in_one_pass()
    {
        // Feature 16 D7: the double-click releases what the press held — the whole hand in one pass,
        // not the one card the pointer points at. Inside releasePick the order is the promise: every
        // carried entry is gone before any edge resolves, and the card-wide reflows land before the
        // routed restores, because a reflow after the restore would draw a restored line straight
        // again. Each edge resolves through its target node's own list — an edge index handed to
        // reflow would look up an unrelated card.
        var rendered = Render(Chain(12));
        var document = rendered.Document;

        // Assert — three passes in the promised order, restoring only edges with neither end carried.
        var pass = Between(document, "function releasePick(indexes)", "function showCard(index)");
        pass.IndexOf("carried.delete(index);").Should().BeLessThan(pass.IndexOf("edgesOfNode.get(index)"));
        pass.IndexOf("reflow(index);").Should().BeLessThan(pass.IndexOf("routed.get(edgeIndex)"));
        pass.Should().Contain("if (carried.has(edge.c === index ? edge.p : edge.c)) return;")
            .And.Contain("setEdge(edgeIndex, path, Number(at.x), Number(at.y));");

        // Assert — the double-click branches on the hand, with today's guard still the first test it
        // can act on, and never on the pick's size.
        var dbl = Between(document, "svg.addEventListener(\"dblclick\"", "svg.addEventListener(\"click\"");
        dbl.IndexOf("if (!carried.has(index)) return;").Should().BeGreaterThan(-1);
        dbl.IndexOf("if (!carried.has(index)) return;").Should().BeLessThan(dbl.IndexOf("releasePick("));
        dbl.Should().Contain("if (hand.length > 1) { releasePick(hand); return; }")
            .And.NotContain("picked.size");
    }

    [Fact]
    public void The_pick_lets_go_on_Escape()
    {
        // Feature 16 D7: Escape releases the pick and nothing else — no card is put back, no panel is
        // closed — and it is heard on document, because the svg holds no focus of its own and an
        // svg-scoped listener would answer a reader who never tabbed to anything. The guard is for
        // the search box: Escape inside a form field clears that field, and a keystroke aimed at the
        // text must not drop the whole pick.
        var rendered = Render(Chain(12));
        var document = rendered.Document;

        // Assert — the listener is on document, clears only the set and its rings, and names neither
        // of the two things it must not touch.
        document.Should().Contain("document.addEventListener(\"keydown\"");
        var escape = Between(document, "document.addEventListener(\"keydown\"", "function setChip");
        escape.Should().Contain("event.key !== \"Escape\"")
            .And.Contain("picked.clear();").And.Contain("paintPick();")
            .And.Contain("INPUT");
        escape.Should().NotContain("release(").And.NotContain("clearSelection(");
    }

    [Fact]
    public void The_page_opens_with_nothing_picked()
    {
        // Feature 16 D6: a page handed out of the viewer is a serialisation of the live DOM, so the
        // rings a captured pick wore would otherwise outlive it. paintPick clears by walking every
        // card and not the set's members — on an opened copy the members are exactly the ones the
        // bytes claim — and its last call in the script is the init pass, after every writer's body
        // and after the last applyChips();, so a captured page opens with nothing claimed.
        var rendered = Render(Chain(12));
        var document = rendered.Document;

        // Assert — the clearing half walks the cards.
        Between(document, "function paintPick()", "function claimPick").Should().Contain("nodes.forEach");

        // Assert — the init call is the script's last word on both.
        document.LastIndexOf("applyChips();").Should().BeLessThan(document.LastIndexOf("paintPick();"));
    }

    [Fact]
    public void The_pick_is_visible_and_is_not_the_focus()
    {
        // Feature 16 D5: the pick's ring is the quieter of the two, and the selectors are equal
        // specificity, so the stylesheet's own order is the only thing that keeps the focused card —
        // the one the panel describes — the loud one. The band keeps its weight under zoom and never
        // steals a pointer from the cards it covers. The selectors reach the rect the way the hot
        // rule does, because a declaration on the group would lose to the child painted directly.
        var rendered = Render(Chain(12));
        var document = rendered.Document;

        // Assert — both rules ship with their selectors, and the order is the promise.
        document.Should().Contain(".node.picked rect{stroke:var(--hot);stroke-width:1.6;fill:#f4f9ff}")
            .And.Contain(".node.hot rect{stroke:var(--hot);stroke-width:2.4;fill:#eaf3ff}")
            .And.Contain("#viewport .marquee");
        document.IndexOf(".node.picked rect").Should().BeLessThan(document.IndexOf(".node.hot rect"));

        // Assert — the band carries its zoom-invariant line and its pass-through pointer.
        document.Should().Contain("vector-effect:non-scaling-stroke")
            .And.Contain("pointer-events:none");
    }

    [Fact]
    public void The_help_line_states_the_new_gestures()
    {
        // Feature 16 D8: the bar under the zoom buttons speaks the gestures the script answers, in
        // the same change that ships them — and keeps promising the ones that were already there.
        var rendered = Render(Chain(12));

        rendered.Document.Should().Contain("ctrl-click or shift-drag to pick several")
            .And.Contain("drag a table to move it")
            .And.Contain("drag the background to pan")
            .And.Contain("click it to deselect");
    }

    [Fact]
    public void A_card_the_reader_carried_stands_where_he_left_it_after_the_picture_is_drawn_again()
    {
        // The reader's report: **Refresh** — or the click that brings a drawn-out cluster back — replaced
        // the document, and with it went every card he had moved by hand, stood back where the arrangement
        // put them. Refactor 23 answers it the other way round: the page hands its places back to the
        // viewer, which builds the next document with them, so the picture arrives already standing where
        // he left it instead of being repainted after it loaded (D1, D2).
        var rendered = Render(Chain(12));

        // Assert — nothing is applied over a page that has finished loading: the replay route has no
        // producer any more, so the rectangle the document emits is the place the card stands at (D2, §4).
        rendered.Document.Should().NotContain("dbclonePlace(")
            .And.NotContain("openingPlacement", "a place is an input to the build, not a patch on the page");

        // The hand-back walks every card the document draws and asks the hide for nothing: a table a chip
        // switched off is stated exactly like one on screen, because the document carries it too (plan D5;
        // refactor 23, D1).
        var state = PlacementStatement(rendered.Document);
        state.Should().Contain("nodes.forEach").And.NotContain("\"off\"");

        // And it states the painted place — the rectangle this document gave the card plus the distance the
        // hand moved it — never the raw offset a rebuild is free to move (plan D3, E2).
        state.Should().Contain("cardBox(")
            .And.Contain("drawable(box.left)").And.Contain("drawable(box.top)");

        // The screen the reader left is reopened from the bar's own markup before the picture is placed in
        // the stage, so a card the selection hides is drawn and then hidden rather than never drawn.
        rendered.Document.IndexOf("applyChips();")
            .Should().BeLessThan(rendered.Document.IndexOf("var opening = openingCamera();"),
                "the chips are applied to the drawn picture before it is placed");
    }

    [Fact]
    public void A_chip_never_asks_the_host_for_another_picture()
    {
        // The reader's report: one click on a schema hid the cluster and drew the whole picture again,
        // so every card he had carried by hand went back to wherever the new arrangement put it. Hiding
        // is a display state (plan D1) — the same thing a copy opened in a browser already does.
        var rendered = Render(Chain(12));

        // Assert — the chip gesture ends where the classes are applied. The handler asks the host for
        // nothing; the one place the selection changes is what states it, so a search reveal that moves
        // a chip is stated too and the window's record cannot lag behind the screen (plan D1, W5).
        ChipHandler(rendered.Document).Should().Contain("applyChips();").And.NotContain("requestRedraw();");
        SetChipBody(rendered.Document).Should().Contain("requestRedraw();");

        // One channel and one payload: the page states which clusters are off and asks a host for
        // nothing else — no request for a new document, no second message (plan D1, §5 rule 4).
        Count(rendered.Document, "host.postMessage(").Should().Be(1);
        rendered.Document.Should().Contain("host.postMessage(JSON.stringify({ off: Array.from(offChips) }));");
    }

    [Fact]
    public void A_document_drawn_for_a_selection_still_names_the_chips_that_claim_each_card()
    {
        // Arrange — two schemas, and the picture drawn with one of them switched off. A selection is a
        // screen state and not an omission: the assembly the application uses hands the renderer the whole
        // catalog, so the cards are numbered by the chips of the catalog and not by the picture's own
        // renumbering, which is the asymmetry E6 reported (plan D1, E6; refactor 23, D1).
        var fixture = CatalogGraphFixture.Create()
            .Table("archive", "imports", 5, Column("id", "integer", isPrimaryKey: true))
            .Table("public", "orders", 1200, Column("id", "integer", isPrimaryKey: true))
            .Table("public", "customers", 40, Column("id", "integer", isPrimaryKey: true))
            .Edge(
                CatalogGraphFixture.TableId("public", "orders"),
                CatalogGraphFixture.TableId("public", "customers"),
                "fk_orders_customers",
                ["customer_id"],
                ["id"]);
        var whole = new CatalogGraphAnalyzer().Analyze(fixture.Build());
        var offChip = whole.Chips.Single(chip => chip.Kind == EClusterChipKind.Schema && chip.Label == "archive").Index;
        var publicChip = whole.Chips.Single(chip => chip.Kind == EClusterChipKind.Schema && chip.Label == "public").Index;
        var rendered = RenderSelection(fixture, offChip);

        // Assert — the bar keeps both switches, the drawn-out cluster off, so the reader has it to switch
        // back on.
        rendered.Document.Should().Contain("aria-pressed=\"false\">archive</button>");
        rendered.Document.Should().Contain("aria-pressed=\"true\">public</button>");
        publicChip.Should().NotBe(offChip);

        // Every card states the chips the catalog claims it by, in the bar's own numbering — a picture built
        // for a selection numbers them by its own model, and then the hide the page performs locally finds no
        // switch for the card it drew out (plan D1, E6). The two schemas here make every chip a switch, so the
        // printed claim is the analyzer's claim whole.
        PrintedClaims(rendered.Document).Should().HaveCount(whole.Nodes.Count, "the document draws a card for every table");
        PrintedClaims(rendered.Document).Should().BeEquivalentTo(
            whole.Nodes.Select(node => string.Join(' ', whole.ChipIndexesByNode[node.Index])),
            "the switched-off cluster's card is emitted claiming the switch that hides it (refactor 23, D1, E1)");
        PrintedClaims(rendered.Document).Should().Contain(
            claim => claim.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(offChip.ToString()),
            "a card of the drawn-out cluster states its own switch");
    }

    [Fact]
    public void A_document_drawn_for_a_selection_states_that_selection_in_its_own_island()
    {
        // Nothing inside the page reads the island's "off" field — the bar seeds itself from its own markup —
        // and the field is kept anyway, because a document saved from the viewer has to state for itself which
        // clusters it was built without: a captured page is never edited, so the selection it opens on has to
        // be in it from the start (plan D7, W25).
        var fixture = CatalogGraphFixture.Create()
            .Table("archive", "imports", 5, Column("id", "integer", isPrimaryKey: true))
            .Table("public", "orders", 1200, Column("id", "integer", isPrimaryKey: true))
            .Table("public", "customers", 40, Column("id", "integer", isPrimaryKey: true));
        var whole = new CatalogGraphAnalyzer().Analyze(fixture.Build());
        var offChip = whole.Chips.Single(chip => chip.Kind == EClusterChipKind.Schema && chip.Label == "archive").Index;

        // Assert — the picture drawn without one schema names exactly that switch.
        var selection = JsonDocument.Parse(RenderSelection(fixture, offChip).Island).RootElement.GetProperty("off");
        selection.EnumerateArray().Select(entry => entry.GetInt32()).Should().BeEquivalentTo(new[] { offChip });

        // And a picture of the whole catalog states nothing switched off, so a saved copy of an ordinary
        // document cannot be mistaken for a filtered one.
        JsonDocument.Parse(SmallCatalog().Island).RootElement.GetProperty("off").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public void A_hand_move_is_stated_by_table_and_not_by_row_number()
    {
        // A hand move lives only in the live document today, so any document replacement deletes the work
        // with it. For the move to survive a redraw it has to be stated by what cannot change between two
        // drawings of the same catalog — the node's own reference — and by where the card was painted.
        var rendered = Render(Chain(12));

        // Assert — the island names every card by the catalog's reference beside its index (plan D3, FR4b).
        rendered.Island.Should().Contain($"\"id\":\"{CatalogGraphFixture.TableId("public", "t00")}\"");

        // The page answers with every card the drawing holds, keyed by that id and stated as the painted
        // canvas place — the rectangle's numbers plus the hand offset, never the raw offset a rebuild is
        // free to move (plan D3, E2). The next document is built with them, so nothing is painted over the
        // finished page (refactor 23, D1, D2).
        rendered.Document.Should().Contain("window.dbclonePlacement = function ()");
        PlacementStatement(rendered.Document).Should().Contain("cardBox(");

        // The camera still arrives through the address the viewer serves the document at — the one place
        // the page reads back on its own — and a copy opened without a viewer states none.
        rendered.Document.Should().Contain("function openingCamera()");
        rendered.Document.Should().Contain("query.has(\"s\")");
    }

    [Fact]
    public void Arrows_between_one_pair_of_tables_keep_their_own_lanes_when_a_table_is_carried()
    {
        // Two constraints can join the same pair of tables. Drawing both again from box to box along
        // one straight line would lay them on top of each other and read as a single relation.
        var rendered = Render(Chain(12));

        rendered.Document.Should().Contain("var lanesOfPair = new Map();")
            .And.Contain("function laneOffset(edgeIndex)")
            .And.Contain("function laneBorderPoint(box, normal, distance, along)")
            .And.Contain("var lane = laneOffset(edgeIndex);");
    }

    [Fact]
    public void A_click_on_the_empty_canvas_leaves_no_selection()
    {
        // A selection has to be as easy to put down as it is to take up: pointing at nothing is the
        // reader asking for no table, so the lit card, the dimmed arrows and the highlighted register
        // row are released and the panel returns to the words it opened with. The gesture counts only
        // when the pointer did not travel, so a pan across the background keeps what was selected.
        var rendered = Render(Chain(12));

        // Assert — the click handler ends on a branch that names nothing, and clearing reaches the panel.
        rendered.Document.Should().Contain("var panelOpening = panel.textContent;")
            .And.Contain("panel.appendChild(element(\"p\", \"meta\", panelOpening));")
            .And.Contain("if (edge) { highlightEdge(Number(edge.getAttribute(\"data-e\"))); return; }")
            .And.Contain("clearSelection();");

        // The opening sentence is stated once, by the markup the document starts with: the script hands
        // it back rather than carrying a second copy that could drift away from the first.
        Count(rendered.Document, "Select a table to see its columns").Should().Be(1);

        // And the reader is told the canvas answers a click.
        rendered.Document.Should().Contain("click it to deselect");
    }

    [Fact]
    public void A_catalog_with_a_middle_is_drawn_the_one_arrangement_and_the_page_keeps_the_arrowheads_apart()
    {
        // One arrangement per catalog and never a second one handed to the reader to switch between:
        // a hub is drawn under the tables that name it exactly as a chain is, and the island states no
        // alternative to toggle into. The room between two arrowheads comes from the border instead —
        // every relation end is dealt a point of its own — so a hub a dozen tables name is still read
        // as a dozen arrows.
        var hub = Render(Hub(14));
        var chain = Render(Chain(14));

        // Assert — one arrangement: no field names another, and no line of the script branches on one.
        hub.Island.Should().NotContain("\"rings\"", "the island states the one drawing it was given");
        chain.Island.Should().NotContain("\"rings\"");
        hub.Document.Should().NotContain("inRings", "the script has no second arrangement to read");
        hub.Document.Should().NotContain("data-zoom=\"star\"", "nobody is offered a picture to toggle");

        // Every arrow of the hub ends on a point of its own: heads that meet on one place are printed
        // as one thick stroke belonging to no table in particular.
        var heads = Heads(Picture(hub.Document));

        heads.Should().HaveCount(hub.Model.Edges.Count, "one head per relation");
        heads.Distinct().Should().HaveCount(heads.Count, "two arrow heads on one point read as one thick arrow");
    }

    [Fact]
    public void The_folded_group_box_answers_the_keyboard_it_offers()
    {
        // Arrange — the box carries role="button" and tabindex="0", so Tab reaches it; a control the
        // reader can reach and then cannot press is a button that does not work.
        var rendered = Render(Ring(9));

        // Assert
        rendered.Document.Should().Contain("svg.addEventListener(\"keydown\"");
        rendered.Document.Should().Contain("event.key !== \"Enter\"");
    }

    [Fact]
    public void Selecting_a_search_hit_can_show_the_card_it_names()
    {
        // Arrange
        var rendered = Render(Chain(12));

        // Assert — revealing a hit asks the picture for a table's card while the island's own lookup is
        // a map. One name for both would leave the map where the reveal calls the function: the call
        // throws, and a search that reports a match then shows nothing at all.
        rendered.Document.Should().Contain("function cardElement(index)");
        rendered.Document.Should().Contain("var card = cardElement(index);");
        rendered.Document.Should().NotContain("function cardOf(");
    }

    [Fact]
    public void Every_arrow_is_pointed_at_from_beside_its_line()
    {
        // Arrange
        var rendered = SmallCatalog();

        // Assert — the line is 1.3 px of ink, which is a hard thing to hit, so a second path with the same
        // geometry lies over it and carries the pointer with a 10 px transparent stroke. It repeats the
        // edge's own data-e, so the highlight, the direction filter and the click handler treat the two as
        // one arrow, and it is written immediately before the label, which is what lets the label's reveal
        // follow the band the reader points at rather than the stroke they cannot land on (FR13).
        Count(rendered.Document, "class=\"edge pick\"").Should().Be(rendered.Model.Edges.Count);
        rendered.Document.Should().Contain(".edge.pick{stroke:transparent;stroke-width:10px");
        rendered.Document.Should().Contain("</path>\n<text class=\"elabel quiet\"");

        // The count line walks the same list, so it must skip the band: two paths per arrow would
        // otherwise state every relation twice.
        rendered.Document.Should().Contain("!element2.classList.contains(\"pick\")");
    }

    [Fact]
    public void No_label_is_printed_on_the_picture()
    {
        // Arrange — two tables and one constraint: even with room to spare the corridor carries the
        // line and nothing else, because text written along the arrows is what made the picture hard
        // to read, and a label that appears only where it fits teaches the reader to distrust the
        // silence of the ones that do not.
        var rendered = SmallCatalog();

        // Assert
        rendered.Model.Edges.Should().ContainSingle();
        rendered.Document.Should().Contain("<text class=\"elabel quiet\"");
        rendered.Document.Should().NotContain("<text class=\"elabel\" ");
        rendered.Document.Should().Contain(">customer_id → id</text>");
    }

    [Fact]
    public void The_script_never_turns_a_string_into_markup()
    {
        // Arrange
        var html = Render(Chain(3)).Document;

        // Assert
        html.Should().NotContain("innerHTML");
        html.Should().NotContain("outerHTML");
        html.Should().NotContain("insertAdjacentHTML");
        html.Should().NotContain("document.write");
        html.Should().NotContain("eval(");
    }

    [Fact]
    public void The_same_catalog_renders_the_same_bytes()
    {
        // Arrange
        var fixture = Chain(24);

        // Act
        var first = Render(fixture).Document;
        var second = Render(fixture).Document;

        // Assert
        second.Should().Be(first);
    }

    [Fact]
    public void The_count_line_states_the_whole_catalog_before_any_filtering()
    {
        // Arrange
        var rendered = SmallCatalog();

        // Assert
        rendered.Document.Should()
            .Contain($"Showing {rendered.Model.TableCount} of {rendered.Model.TableCount} tables · " +
                $"{rendered.Model.RelationCount} of {rendered.Model.RelationCount} relations");
    }

    [Fact]
    public void Every_chip_a_reader_can_switch_is_a_button_that_names_the_tables_it_claims()
    {
        // Arrange
        var fixture = CatalogGraphFixture.Create()
            .Table("public", "orders")
            .Table("public", "customers")
            .Table("sales", "lonely")
            .Edge(CatalogGraphFixture.TableId("public", "orders"), CatalogGraphFixture.TableId("public", "customers"));
        var rendered = Render(fixture);

        // Assert
        Count(rendered.Document, "class=\"chip on\"").Should().Be(rendered.Model.Chips.Count);
        foreach (var chip in rendered.Model.Chips)
        {
            rendered.Document.Should().Contain($"data-c=\"{chip.Index}\"");
        }

        rendered.Document.Should().Contain("<span class=\"hint\">", "two schemas make the isolating gesture worth naming");
        rendered.Document.Should().NotContain("<span>unconnected</span>",
            "the chip already says that word, and the bar may not say it twice");

        var lonely = rendered.Model.NodeIndexesById[CatalogGraphFixture.TableId("sales", "lonely")];
        var claims = string.Join(' ', rendered.Model.ChipIndexesByNode[lonely]);
        claims.Should().EndWith(UnconnectedChip(rendered.Model), "the unconnected chip claims it");
        rendered.Document.Should().Contain($"data-n=\"{lonely}\" data-c=\"{claims}\"");
    }

    [Fact]
    public void A_catalog_with_one_schema_states_it_once_instead_of_offering_a_switch()
    {
        // Arrange
        var fixture = CatalogGraphFixture.Create()
            .Table("public", "orders")
            .Table("public", "customers")
            .Table("public", "lonely")
            .Edge(CatalogGraphFixture.TableId("public", "orders"), CatalogGraphFixture.TableId("public", "customers"));
        var rendered = Render(fixture);

        // Assert
        var schemaChip = rendered.Model.Chips.Should().ContainSingle(chip => chip.Kind == EClusterChipKind.Schema).Subject;
        rendered.Document.Should().NotContain($"class=\"chip on\" data-c=\"{schemaChip.Index}\"",
            "a lone schema chip can only hide every table at once");
        rendered.Document.Should().Contain("<span>schema</span>");
        rendered.Document.Should().Contain("<b>public</b>");
        rendered.Document.Should().NotContain("class=\"hint\"");

        var lonely = rendered.Model.NodeIndexesById[CatalogGraphFixture.TableId("public", "lonely")];
        var claims = string.Join(' ', rendered.Model.ChipIndexesByNode[lonely]);
        claims.Should().Contain(schemaChip.Index.ToString(), "the analysis keeps the claim");
        rendered.Document.Should().Contain($"data-n=\"{lonely}\" data-c=\"{UnconnectedChip(rendered.Model)}\"",
            "a stated schema must not claim, or the unconnected switch would change nothing");
    }

    [Fact]
    public void The_name_and_the_count_are_printed_inside_the_card()
    {
        // Arrange
        var rendered = SmallCatalog();
        var node = rendered.Document[rendered.Document.IndexOf("<g class=\"node", StringComparison.Ordinal)..];

        // Assert
        rendered.Document.Should().NotContain("class=\"rows\"", "the rectangle carries no number of its own");
        Count(rendered.Document, "class=\"count\"").Should().Be(2);
        rendered.Document.Should().Contain(">1,200 rows<").And.Contain(">40 rows<");

        var box = Regex.Match(node, "<rect x=\"(?<x>[0-9.]+)\" y=\"(?<y>[0-9.]+)\" width=\"(?<w>[0-9.]+)\" height=\"(?<h>[0-9.]+)\"");
        var name = Regex.Match(node, "<text class=\"name\" x=\"(?<x>[0-9.]+)\" y=\"(?<y>[0-9.]+)\">(?<text>[^<]*)</text>");
        var count = Regex.Match(node, "<text class=\"count\" x=\"(?<x>[0-9.]+)\" y=\"(?<y>[0-9.]+)\">(?<text>[^<]*)</text>");

        box.Success.Should().BeTrue("a table is drawn as a rectangle");
        name.Success.Should().BeTrue("the table's name is on the picture");
        count.Success.Should().BeTrue("the row count is on the picture");

        var (left, top, width, height) = (Number(box, "x"), Number(box, "y"), Number(box, "w"), Number(box, "h"));

        Number(name, "x").Should().BeGreaterThan(left, "the name is inside the card, not beside it");
        Number(count, "x").Should().Be(Number(name, "x"), "both lines start on the same edge");
        Number(name, "y").Should().BeInRange(top, top + height);
        Number(count, "y").Should().BeGreaterThan(Number(name, "y")).And.BeLessThan(top + height);
        height.Should().Be(GraphCard.Height);
        width.Should().BeApproximately(
            GraphCard.Width(name.Groups["text"].Value, count.Groups["text"].Value),
            0.01,
            "the card is measured by the two lines it prints");
    }

    [Fact]
    public void A_cyclic_group_opens_as_one_supernode_over_hidden_members()
    {
        // Arrange
        var rendered = Render(Ring(9));

        // Assert
        var group = rendered.Model.CyclicGroups.Should().ContainSingle().Subject;
        group.IsCollapsed.Should().BeTrue();
        rendered.Document.Should().Contain($"<g class=\"super\" data-g=\"{group.Number}\"");
        rendered.Document.Should().Contain("↺ 9");
        Count(rendered.Document, $"data-m=\"{group.Number}\"").Should().Be(9);
        foreach (var member in group.MemberNodeIndexes)
        {
            Count(rendered.Document, $"data-n=\"{member}\" data-c=").Should().Be(1);
        }

        rendered.Document.Should().Contain(" member hidden");
    }

    [Fact]
    public void A_catalog_opens_with_nothing_hidden_unless_a_table_was_selected()
    {
        // Arrange
        var rendered = Render(Chain(24));

        // Assert
        rendered.Model.InitialView.ShowsWholeGraph.Should().BeTrue();
        rendered.Document.Should().NotContain(" away");
    }

    [Fact]
    public void A_search_hit_reveals_the_table_it_names()
    {
        // The reader's report: a search for a table the picture was not showing selected a card that
        // stayed display:none, so nothing in the picture changed and the search read as broken. A card
        // is hidden three ways — outside the neighbourhood the view opened on from the selected table
        // (`away`), a chip the reader switched off (`off`), a collapsed cyclic group (`hidden`) — and a hit
        // has to undo the one it meets before it selects the card (FR13, D8).
        var rendered = Render(Chain(70), CatalogGraphFixture.TableId("public", "t00"));

        rendered.Model.InitialView.ShowsWholeGraph.Should().BeFalse("the fixture opens on the table that was selected");
        rendered.Document.Should().Contain("class=\"node cap away\"");
        rendered.Model.SearchIndex.Should().Contain(
            entry => entry.Text == "t69",
            "a search covers the whole catalog, not only what is on screen");

        rendered.Document.Should().Contain("showCard(Number(row.getAttribute(\"data-n\")))");
        rendered.Document.Should().Contain("card.classList.remove(\"away\")");
        rendered.Document.Should().Contain("setChip(chip, true)");
        rendered.Document.Should().Contain("toggleGroup(Number(group))");
        rendered.Document.Should().Contain("focusNode(index)");

        // A card taken to a place nobody can see is still a search that appears to do nothing, so the
        // picture is moved to the card, and the arrows it joins to tables already on screen come back
        // with it while the count line restates what the picture now shows (D7, D8a).
        rendered.Document.Should().Contain("bringIntoView(index)");
        rendered.Document.Should().Contain("if (neighbour && shown(neighbour)) element2.classList.remove(\"away\")");
        rendered.Document.Should().Contain("!element2.classList.contains(\"away\")");
        rendered.Document.Should().Contain("\\u2014 filtered");
    }

    [Fact]
    public void An_arrow_to_a_table_the_picture_is_not_showing_is_not_drawn()
    {
        // The same opening view: an arrow was drawn to a position where no card stands, so the picture
        // pointed at nothing and the count line claimed the whole catalog. An arrow whose table is not
        // drawn now carries that table's own `away` class, and is revealed with it (D8a).
        var rendered = Render(Chain(70), CatalogGraphFixture.TableId("public", "t00"));
        var shown = rendered.Model.InitialView.VisibleNodeIndexes;

        // Assert
        Count(rendered.Document, "class=\"edge away\" data-e").Should().Be(
            rendered.Model.Edges.Count(edge => !shown.Contains(edge.ChildIndex) || !shown.Contains(edge.ParentIndex)));
        Count(rendered.Document, "class=\"edge pick away\" data-e").Should().Be(
            Count(rendered.Document, "class=\"edge away\" data-e"),
            "the band that takes the pointer is hidden with the line it covers");
        rendered.Document.Should().Contain("edges.forEach(function (element2) { element2.classList.remove(\"away\"); });");
    }

    [Fact]
    public void The_panel_states_the_table_it_names_instead_of_pointing_at_the_catalog_files()
    {
        // The reader's report: selecting a table ended in "full definitions, including index DDL, are
        // in the catalog at schema/tables.json", which asks the reader to leave the document and read
        // the folder's JSON by hand. The panel states the key, the unique constraints, the indexes by
        // the columns they cover, and the check constraints itself (D10).
        var rendered = SmallCatalog();
        var island = JsonDocument.Parse(rendered.Island).RootElement;
        var orders = island.GetProperty("details").EnumerateArray()
            .Single(detail => detail.GetProperty("name").GetString() == "orders");

        // Assert — every fact the panel prints came from the catalog, not from a sentence about it.
        orders.GetProperty("pk").GetProperty("name").GetString().Should().Be("orders_pkey");
        orders.GetProperty("pk").GetProperty("cols")[0].GetString().Should().Be("id");
        orders.GetProperty("uq")[0].GetProperty("name").GetString().Should().Be("uq_orders_external");
        orders.GetProperty("uq")[0].GetProperty("cols")[0].GetString().Should().Be("external_ref");
        orders.GetProperty("idx")[0].GetProperty("name").GetString().Should().Be("ix_orders_customer");
        orders.GetProperty("idx")[0].GetProperty("cols")[0].GetString().Should()
            .Be("customer_id", "an index is stated by the columns it covers");
        orders.GetProperty("idx")[0].GetProperty("def").GetString()
            .Should().Be("CREATE INDEX ix_orders_customer ON public.orders USING btree (customer_id)",
                "the folder's own statement is carried, so a catalog that states no columns can still print it");
        orders.GetProperty("ck")[0].GetProperty("text").GetString().Should().Be("total >= 0");

        rendered.Document.Should().Contain("definitionList(detail)");
        rendered.Document.Should().Contain("\"Definition (\"");
        rendered.Document.Should().NotContain("Full definitions");
        rendered.Document.Should().NotContain("schema/tables.json");
    }

    [Fact]
    public void An_index_prints_its_columns_and_falls_back_to_the_captured_text_when_none_are_stated()
    {
        // A reader wants to know which columns an index covers, not to read a SQL statement to find out.
        // The catalog states the columns as data, so the panel prints them and keeps the engine's text
        // out of the way. A folder captured before the columns were recorded states none, and there the
        // text is the only surviving record of the key, so it is printed rather than nothing.
        var rendered = Render(CatalogGraphFixture.Create()
            .Table("public", "orders", 12, Column("id", "bigint", isPrimaryKey: true), Column("customer_id", "bigint"))
                .Index(
                    "ix_orders_customer",
                    definition: "CREATE INDEX ix_orders_customer ON public.orders USING btree (customer_id)",
                    columns: ["customer_id"])
                .Index("ix_orders_old", definition: "CREATE INDEX ix_orders_old ON public.orders USING btree (id)"));
        var orders = JsonDocument.Parse(rendered.Island).RootElement.GetProperty("details").EnumerateArray()
            .Single(detail => detail.GetProperty("name").GetString() == "orders");

        // Assert
        orders.GetProperty("idx")[0].GetProperty("cols")[0].GetString().Should().Be("customer_id");
        orders.GetProperty("idx")[1].TryGetProperty("cols", out var unstated).Should().BeFalse(
            "a folder that stated no columns writes none, which is not the same as an index over nothing");
        orders.GetProperty("idx")[1].GetProperty("def").GetString()
            .Should().Be("CREATE INDEX ix_orders_old ON public.orders USING btree (id)");

        // The row: columns when they are known, and the captured text only when they are not.
        rendered.Document.Should().Contain(
            "known ? \"index (\" + index.cols.join(\", \") + \")\" : \"index\"",
            "an index is named by the columns it covers");
        rendered.Document.Should().Contain(
            "text: known ? null : index.def",
            "the engine's statement is shown only where the catalog states no key");
    }

    [Fact]
    public void Two_constraints_joining_the_same_columns_are_told_apart_by_their_names()
    {
        // The reader's report: the panel printed the same line twice. The label joins the child's
        // columns to the parent's, so two constraints on one column pair read identically — only the
        // constraint's name and its rule tell them apart, and both are printed on the row.
        var lines = CatalogGraphFixture.TableId("public", "order_lines");
        var products = CatalogGraphFixture.TableId("public", "products");
        var rendered = Render(CatalogGraphFixture.Create()
            .Table("public", "products", 10, Column("id", "bigint", isPrimaryKey: true))
            .Table("public", "order_lines", 90, Column("product_id", "bigint"))
            .Edge(lines, products, "fk_lines_products", ["product_id"], ["id"], mandatory: true)
            .Edge(lines, products, "fk_lines_products_alt", ["product_id"], ["id"]));

        var labels = JsonDocument.Parse(rendered.Island).RootElement.GetProperty("edges")
            .EnumerateArray()
            .Select(edge => edge.GetProperty("label").GetString())
            .ToList();

        // Assert — the two labels are the same text, which is exactly why the row may not stop there.
        labels.Should().HaveCount(2);
        labels[0].Should().Be(labels[1], "the label names the columns, and both constraints join the same ones");
        rendered.Island.Should().Contain("fk_lines_products_alt");
        rendered.Document.Should().Contain("button.appendChild(element(\"b\", \"mono\", edge.name || \"(unnamed constraint)\"))");
        rendered.Document.Should().Contain("button.appendChild(element(\"span\", \"mono\", columnText(edge)))");
        rendered.Document.Should().Contain("button.appendChild(element(\"span\", \"note\", ruleText(edge)))");
        rendered.Document.Should().Contain("the child row cannot lose its parent");
        rendered.Document.Should().Contain("the child row may have no parent");
    }

    [Fact]
    public void One_to_one_is_marked_when_a_key_of_the_child_covers_its_columns_exactly()
    {
        // The reader asked why every arrow meant many-to-one. A foreign key always references a unique
        // key, so the parent end is always one; only the child end can say something else, and the
        // catalog proves it only when a key of the child has exactly the referencing columns as its
        // column set (D14.1, D14.2).
        var rendered = Render(Shapes());
        var edges = Edges(rendered.Island);

        var settings = edges.Single(edge => edge.GetProperty("name").GetString() == "fk_settings_customers");
        settings.GetProperty("one").GetBoolean().Should().BeTrue("user_settings is keyed on user_id alone");
        settings.GetProperty("exact").GetBoolean().Should().BeTrue("the child row cannot be absent either");

        var orders = edges.Single(edge => edge.GetProperty("name").GetString() == "fk_orders_customers");
        orders.GetProperty("one").GetBoolean().Should().BeFalse("a key on id says nothing about customer_id");

        rendered.Document.Should().Contain("exactly one child row names each parent");
        rendered.Document.Should().Contain("the child row cannot lose its parent",
            "a constraint the catalog cannot prove keeps the sentence it always had");

        // Containment is not proof: a key on (user_id, tenant) does not cover user_id alone.
        var wide = Render(CatalogGraphFixture.Create()
            .Table("public", "customers", 40, Column("id", "bigint", isPrimaryKey: true))
                .PrimaryKey("customers_pkey", "id")
            .Table("public", "user_settings", 40, Column("user_id", "bigint"), Column("tenant", "bigint"))
                .PrimaryKey("user_settings_pkey", "user_id", "tenant")
            .Edge(
                CatalogGraphFixture.TableId("public", "user_settings"),
                CatalogGraphFixture.TableId("public", "customers"),
                "fk_settings_customers",
                ["user_id"],
                ["id"],
                mandatory: true));

        var wider = Edges(wide.Island).Single();
        wider.GetProperty("one").GetBoolean().Should().BeFalse("the key covers more columns than the constraint does");
        wider.GetProperty("exact").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public void A_unique_index_alone_does_not_make_a_constraint_one_to_one()
    {
        // A unique index proves uniqueness over the columns it names, and the catalog now names them,
        // but nothing records its predicate: a partial unique index would be taken for a key over the
        // whole table. The bar is therefore left off even when the columns match, which is the safe
        // direction to be wrong in — a mark that is missing reads as the default, while a bar printed
        // on a pair that is really many-to-one states something the database does not allow (D14.2).
        var rendered = Render(CatalogGraphFixture.Create()
            .Table("public", "customers", 40, Column("id", "bigint", isPrimaryKey: true))
                .PrimaryKey("customers_pkey", "id")
            .Table("public", "user_settings", 40, Column("user_id", "bigint"))
                .Index(
                    "ux_settings_user",
                    unique: true,
                    definition: "CREATE UNIQUE INDEX ux_settings_user ON public.user_settings USING btree (user_id)",
                    columns: ["user_id"])
            .Edge(
                CatalogGraphFixture.TableId("public", "user_settings"),
                CatalogGraphFixture.TableId("public", "customers"),
                "fk_settings_customers",
                ["user_id"],
                ["id"],
                mandatory: true));

        var edge = Edges(rendered.Island).Single();
        edge.GetProperty("one").GetBoolean().Should().BeFalse(
            "the index names its columns here, so the rule is not keyed off a missing list — it is the "
            + "unstated predicate that keeps the bar off");
        Count(Picture(rendered.Document), "marker-start=\"").Should().Be(0,
            "many is the case the picture does not print, so an unproven pair carries no mark at all");

        var settings = JsonDocument.Parse(rendered.Island).RootElement.GetProperty("details").EnumerateArray()
            .Single(detail => detail.GetProperty("name").GetString() == "user_settings");
        settings.GetProperty("idx")[0].GetProperty("unique").GetBoolean()
            .Should().BeTrue("the fact is in the panel by name and by uniqueness, which is what the reader can see");
    }

    [Fact]
    public void A_link_table_is_named_from_its_primary_key_and_its_two_constraints()
    {
        // No engine declares many-to-many: it emerges from a table whose key is exactly the two
        // columns it points through. The name is an inference, so the panel says so (D14.3).
        var rendered = Render(Shapes());
        var joiner = Nodes(rendered.Island).Single(node => node.GetProperty("name").GetString() == "issue_labels");

        joiner.GetProperty("join").GetString().Should().Be("join table of issues and labels");
        rendered.Document.Should().Contain("join table of issues and labels (inferred)",
            "the card's tooltip carries the same words the panel prints");
        rendered.Document.Should().Contain("card.join + \" \\u2014 inferred\"");
        rendered.Document.Should().Contain("panel.appendChild(element(\"h2\", null, titleOf(detail, cardOf.get(index))));");

        // A link table with a surrogate key is not named, and nothing is printed in its place.
        var id = CatalogGraphFixture.TableId("public", "issue_labels");
        var surrogate = Render(CatalogGraphFixture.Create()
            .Table("public", "issues", 90, Column("id", "bigint", isPrimaryKey: true))
                .PrimaryKey("issues_pkey", "id")
            .Table("public", "labels", 12, Column("id", "bigint", isPrimaryKey: true))
                .PrimaryKey("labels_pkey", "id")
            .Table("public", "issue_labels", 500, Column("id", "bigint", isPrimaryKey: true))
                .PrimaryKey("issue_labels_pkey", "id")
            .Edge(id, CatalogGraphFixture.TableId("public", "issues"), "fk_issue_labels_issue", ["issue_id"], ["id"], mandatory: true)
            .Edge(id, CatalogGraphFixture.TableId("public", "labels"), "fk_issue_labels_label", ["label_id"], ["id"], mandatory: true));

        Nodes(surrogate.Island).Single(node => node.GetProperty("name").GetString() == "issue_labels")
            .TryGetProperty("join", out _).Should().BeFalse("a surrogate key is not the union of the foreign keys");
    }

    [Fact]
    public void Every_arrow_carries_its_mark_on_the_line_and_not_on_the_band()
    {
        // The mark hangs off the painted path, so an arrow that is away, switched off or folded takes
        // it with it. The band that takes the pointer repeats the same geometry, so a mark on it
        // would double every arrow (D14.4). Many-to-one is the shape of nearly every constraint in a
        // catalog, so it is drawn with no mark of its own: a fork printed on every line states the
        // definition of a foreign key over and over while saying nothing about the pair.
        var rendered = Render(Shapes());
        var picture = Picture(rendered.Document);
        var edges = rendered.Model.Edges.Count;
        var one = rendered.Model.Edges.Count(edge => edge.IsOneToOne);

        Count(rendered.Document, "<marker id=\"head\"").Should().Be(1);
        Count(rendered.Document, "<marker id=\"one\"").Should().Be(1, "a definition written twice would drift");
        Count(rendered.Document, "<marker id=\"many\"").Should().Be(0, "the marks live in one defs the key samples too");
        rendered.Document.Should().Contain(
            "<marker id=\"head\" viewBox=\"0 0 10 10\" refX=\"9\" refY=\"5\" markerWidth=\"9\" markerHeight=\"9\"",
            "the head keeps the size it was released with: the room between arrowheads comes from the border, not from a smaller mark");
        rendered.Document.Should().Contain(
            "<marker id=\"one\" viewBox=\"0 0 10 10\" refX=\"0\" refY=\"5\" markerWidth=\"8\" markerHeight=\"8\" orient=\"auto\">"
            + "<path d=\"M 7 0 L 7 10\" stroke=\"#8b949e\" stroke-width=\"2.5\" fill=\"none\"/></marker>",
            "the bar keeps the size and weight it was released with: the room between neighbouring ends comes from the border, not from a smaller mark");

        // One mark per painted line: every arrow is written twice, so a mark on the band would make
        // this count twice the number of one-to-one constraints.
        Count(picture, "marker-start=\"").Should().Be(one);
        Count(picture, "marker-start=\"url(#one)\"").Should().Be(one);
        Count(picture, "marker-end=\"url(#head)\"").Should().Be(edges);
        Count(picture, "class=\"edge pick\"").Should().Be(edges);

        // A mark is an attribute of the painted path, and that fixes the order the writer emits: the
        // path's own data closes first and the marks follow it. A mark written while the data is still
        // open lands inside it — no mark is drawn and the geometry is invalid from there on — so the
        // data is asserted to hold no attribute at all, and a one-to-one arrow to carry its bar between
        // its own data and the head it points with (D2).
        var painted = Regex.Matches(picture, "<path class=\"edge[^>]*>")
            .Select(match => match.Value)
            .Where(tag => !tag.Contains("pick", StringComparison.Ordinal))
            .ToList();

        painted.Should().HaveCount(edges, "one painted path per constraint");

        foreach (var path in painted)
        {
            Regex.Match(path, " d=\"([^\"]*)\"").Groups[1].Value.Should()
                .NotContain("marker-", "the path data closes before any mark is written");
        }

        painted.Should().Contain(
            path => Regex.IsMatch(path, " d=\"[^\"]*\" marker-start=\"url\\(#one\\)\" marker-end=\"url\\(#head\\)\">$"),
            "the bar hangs between the path's own data and the head it points with");
    }

    [Fact]
    public void The_legend_draws_the_shape_it_explains()
    {
        // A reader who meets a mark once needs the key once, and needs to see it rather than build it
        // from a word. Every row samples the shape in the picture's own defs; the two cardinality rows then
        // lead with the relationship name every ER editor shares — many-to-one (N:1), one-to-one (1:1) — and
        // follow it with one plain sentence naming the source and the target table (D5). The bar is a
        // maximum and is never called "exactly one": optionality is decided by a value or a trigger, which
        // the catalog does not carry. The reasoning behind each row is the manual's, not the key's: a
        // paragraph printed beside a 48-pixel sample is a legend nobody reads.
        var rendered = Render(Shapes());

        Count(rendered.Document, "<ul class=\"legend\">").Should().Be(1);
        Count(rendered.Document, "<svg class=\"key\"").Should().Be(6, "one drawn sample per row");

        rendered.Document.Should().Contain(
            "<b>many-to-one (N:1)</b> multiple records in the source table can reference the same record in the target table",
            "the plain arrow leads with the name every ER editor gives it, and explains it in one sentence");
        rendered.Document.Should().Contain(
            "<b>one-to-one (1:1)</b> each record in the target table can be referenced by at most one record in the source table");
        rendered.Document.Should().Contain("<b>dashed</b> the table it points at is not in this catalog");
        // The key has no row for a curve, because the picture bends nothing round a card: every relation is
        // one straight chord and the cards are painted over the ink, so the only curve a reader can meet is
        // the loop a table draws to itself — and that has a row of its own.
        rendered.Document.Should().NotContain("<b>curve</b>", "nothing in the picture goes round a card");
        rendered.Document.Should().Contain("<b>loop</b> the table points at itself — the one curve the picture draws");
        rendered.Document.Should().Contain(
            "<b>card</b> one table: its name and row count; no relation runs behind a table it does not join");
        rendered.Document.Should().Contain("<b>collapsed</b> a cyclic group as one box; select to expand");
        rendered.Document.Should().NotContain("many rows to one row", "the abstract cardinality never said which end it was drawn from");

        // The rows are read back out of the document so the two that name a relationship can be pinned by
        // their label: a description of many-to-one is not the name of it, and a reader of ER diagrams looks
        // for the name.
        var rows = Regex.Matches(rendered.Document, "<b>([^<]+)</b> ([^<]+)</li>")
            .Select(match => (Label: match.Groups[1].Value, Meaning: match.Groups[2].Value))
            .ToList();

        rows.Should().HaveCount(6, "every row states its conclusion in words");
        rows.Take(2).Should().OnlyContain(
            row => row.Label.Contains("(N:1)", StringComparison.Ordinal)
                || row.Label.Contains("(1:1)", StringComparison.Ordinal),
            "a cardinality row leads with the relationship name every ER editor shares, not a description of one");
        // The bar is a maximum. "Exactly one" is a fact of one constraint — a NOT NULL column under a
        // key — and the panel states it for that constraint; a key that judges every arrow may not.
        var legendStart = rendered.Document.IndexOf("<ul class=\"legend\">", StringComparison.Ordinal);
        var legendEnd = rendered.Document.IndexOf("</ul>", legendStart, StringComparison.Ordinal);
        var legend = rendered.Document[legendStart..legendEnd];

        legend.Should().NotContain("exactly one", "the key describes every arrow, so it cannot state a minimum");
        legend.Should().NotContain("one and only one", "that states a minimum a foreign key cannot enforce");

        // The shapes the key samples are defined once, in a block written ahead of everything that
        // references them — a key reaching back into the picture, or a second copy of a definition,
        // are both ways for the two to drift apart.
        var defined = rendered.Document.IndexOf("<svg class=\"marks\"", StringComparison.Ordinal);
        defined.Should().BeGreaterThan(-1);
        rendered.Document.IndexOf("<ul class=\"legend\">", StringComparison.Ordinal).Should().BeGreaterThan(defined);
        rendered.Document.IndexOf("<g id=\"viewport\"", StringComparison.Ordinal).Should().BeGreaterThan(defined);
    }

    [Fact]
    public void The_key_costs_the_picture_one_line_until_it_is_asked_for()
    {
        // The key teaches every mark once; a reader who has learnt them should not pay for the lesson
        // on every open, so it hangs under the header closed. It is a native disclosure — no script,
        // no state to lose — and every row is in the document either way, so opening it needs no
        // render and nothing the picture says is behind a control (D14.5).
        var document = Render(Shapes()).Document;

        Count(document, "<details class=\"keyed\">").Should().Be(1);
        Regex.Match(document, "<details class=\"keyed\"[^>]*>").Value.Should()
            .NotContain("open", "the picture keeps the screen until the key is asked for");

        var offered = document.IndexOf("<summary>", StringComparison.Ordinal);
        var rows = document.IndexOf("<ul class=\"legend\">", StringComparison.Ordinal);
        var closed = document.IndexOf("</details>", StringComparison.Ordinal);

        offered.Should().BeGreaterThan(-1, "a folded key that cannot be opened would lose the lesson");
        rows.Should().BeGreaterThan(offered, "the rows fold behind the line that offers them");
        closed.Should().BeGreaterThan(
            document.IndexOf("<b>collapsed</b>", StringComparison.Ordinal),
            "every row folds, not only the first few");
        Count(document, "<svg class=\"key\"").Should().Be(6, "folding the key removes no row from it");
    }

    [Fact]
    public void A_mark_never_prints_on_the_mark_of_the_end_beside_it()
    {
        // Keeping two arrows from merging is two rules: the border deals every end its own point at
        // least GraphGeometryContract.MinimumPortStep away from the next, and a mark's own ink has to fit inside that
        // room with a gap left over. A marker scales with the line it hangs on (markerUnits defaults to
        // stroke-width), so the line's width is part of its ink. All three numbers are read back from
        // the drawing rather than repeated here, so fattening a mark or thinning the room fails.
        var document = Render(Shapes()).Document;

        var ink = MarkInk(document, "head");
        var bar = MarkInk(document, "one");

        // Room enough for the ink is not room enough: a step that leaves a third of a pixel printed the
        // two heads as one thick mark, which is what made a card with two neighbours look like a card
        // with one arrow whose head was drawn twice (D4).
        (GraphGeometryContract.MinimumPortStep - ink).Should().BeGreaterThanOrEqualTo(6, "two neighbouring heads would print as one thick arrow");
        (GraphGeometryContract.MinimumPortStep - bar).Should().BeGreaterThanOrEqualTo(6, "a bar would print on the head of the end beside it");
    }

    [Fact]
    public void A_catalog_document_states_its_origin_in_the_words_it_always_had()
    {
        // Feature 11 changes what a document *can* describe, never what a catalog's document says: the
        // header keeps its folder, its format version and its moment (D8).
        var rendered = Render(CatalogGraphFixture.Create()
            .Table("public", "orders", 1200, Column("id", "bigint", isPrimaryKey: true))
            .Table("public", "customers", 40, Column("id", "bigint", isPrimaryKey: true))
            .Edge(
                CatalogGraphFixture.TableId("public", "orders"),
                CatalogGraphFixture.TableId("public", "customers"),
                "fk_orders_customers",
                ["customer_id"],
                ["id"])
            .WithoutData());

        // Assert
        rendered.Document.Should().Contain("<title>Relationships \u2014 fixture</title>");
        rendered.Document.Should().Contain("catalog <b title=\"C:\\catalogs\\fixture\">fixture</b>");
        rendered.Document.Should().Contain("format version 3");
        rendered.Document.Should().Contain("postgresql \u00b7 generated 2026-11-10 16:00");
        rendered.Document.Should().Contain("no row data was captured");
        rendered.Document.Should().Contain("aria-label=\"Search the catalog\"");
        rendered.Document.Should().Contain("no data captured");
        rendered.Document.Should().NotContain("live database");
        rendered.Document.Should().NotContain("rows are not counted here");
    }

    [Fact]
    public void A_live_document_names_the_database_and_never_speaks_of_a_catalog()
    {
        // A live read is not a catalog: there is no format to state and no row count was measured, so
        // every sentence that described a captured artefact is replaced by one that describes a read
        // (D8, D9). The outside table is drawn, so the register and the key state the live words too.
        var orders = CatalogGraphFixture.TableId("public", "orders");
        var absent = "table:absent.audit";
        var rendered = Render(CatalogGraphFixture.Create()
            .Live("testdb", "test.example.com:5432/testdb")
            .Table("public", "orders", columns: Column("id", "bigint", isPrimaryKey: true))
            .Table("public", "customers", columns: Column("id", "bigint", isPrimaryKey: true))
            .Outside(absent, "absent", "audit")
            .Edge(orders, CatalogGraphFixture.TableId("public", "customers"), "fk_orders_customers", ["customer_id"], ["id"])
            .Edge(orders, absent, "fk_orders_audit", ["audit_id"], ["id"]));

        // Assert — the origin the document states.
        rendered.Document.Should().Contain("<title>Relationships \u2014 testdb</title>");
        rendered.Document.Should().Contain("live database <b title=\"test.example.com:5432/testdb\">testdb</b>");
        rendered.Document.Should().Contain("postgresql \u00b7 read 2026-11-10 16:00");
        rendered.Document.Should().NotContain("format version");

        // Assert — the live words, and not one catalog literal anywhere in the document.
        // A live read counted no rows for any table, which is a fact about the origin: the header states
        // it once and no card repeats it (plan D1, D2).
        rendered.Document.Should().Contain("postgresql \u00b7 read 2026-11-10 16:00 \u00b7 rows are not counted here</p>");
        Count(rendered.Document, "rows are not counted here").Should().Be(1);
        // The line a captured card carries is the figure the read measured for that one table: the
        // relations that meet it. A table the read did not return states what makes it outside instead
        // (D4), so this document prints one count line per card.
        Count(rendered.Document, "class=\"count\" x=").Should().Be(3);
        rendered.Document.Should().Contain(">not in this view</text>");
        rendered.Document.Should().Contain("outside this view");
        rendered.Document.Should().Contain("the table it points at is not in this view");
        rendered.Document.Should().Contain("aria-label=\"Search this view\"");
        rendered.Document.Should().NotContain("no row data was captured");
        rendered.Document.Should().NotContain("no data captured");
        rendered.Document.Should().NotContain("not in this catalog");
        rendered.Document.Should().NotContain("outside the catalog");
        rendered.Document.Should().NotContain("the table it points at is not in this catalog");
        rendered.Document.Should().NotContain("Search the catalog");
        rendered.Document.Should().NotContain("a table the catalog does not name");
    }

    [Fact]
    public void A_live_card_states_the_relations_that_meet_it_and_is_measured_by_those_words()
    {
        // Arrange — the shape the live read of an auth schema drew: names of 14 to 23 characters, none of
        // them a table whose rows were counted.
        var rendered = Render(CatalogGraphFixture.Create()
            .Live("testdb", "test.example.com:5432/testdb")
            .Table("public", "orders", columns: Column("id", "bigint", isPrimaryKey: true))
            .Table("public", "customers", columns: Column("id", "bigint", isPrimaryKey: true)));
        var document = rendered.Document;

        // Assert — no rows were counted for any table, which is a fact about the origin and stays in the
        // header; what the read did measure for one table is how many relations meet it, and the card
        // prints that (plan D1, D2).
        Count(document, "class=\"count\"")
            .Should().Be(2, "a live card states the figure the read measured for that one table");
        document.Should().Contain(">references 0, referenced by 0</text>");
        Count(document, "rows are not counted here").Should().Be(1, "the reason is stated once, off the cards");
        document.Should().NotContain("\u2014 \u2014", "the tooltip leaves no empty place between two separators");
        document.Should().NotContain(
            "references 0, referenced by 0 \u2014 references", "the two counts are never said twice on one card");

        // Assert — the card is as wide as the longer of the two lines it prints.
        var card = document[document.IndexOf("<g class=\"node", StringComparison.Ordinal)..];
        var box = Regex.Match(card, "<rect x=\"(?<x>[0-9.]+)\" y=\"(?<y>[0-9.]+)\" width=\"(?<w>[0-9.]+)\"");
        var name = Regex.Match(card, "<text class=\"name\"[^>]*>(?<text>[^<]*)</text>");

        box.Success.Should().BeTrue("a table is drawn as a rectangle");
        name.Success.Should().BeTrue("the table's name is on the picture");
        Number(box, "w").Should().Be(
            GraphCard.Width(name.Groups["text"].Value, "references 0, referenced by 0"),
            "the card is measured by the words it prints");
    }

    /// <summary>How wide one mark is drawn in the picture, in pixels, ink and all.</summary>
    private static double MarkInk(string document, string id)
    {
        var width = double.Parse(
            Regex.Match(document, "<marker id=\"" + id + "\"[^>]*markerWidth=\"([0-9.]+)\"").Groups[1].Value,
            CultureInfo.InvariantCulture);
        var stroke = double.Parse(
            Regex.Match(document, @"\.edge\{[^}]*stroke-width:([0-9.]+)").Groups[1].Value,
            CultureInfo.InvariantCulture);

        return width * stroke;
    }

    /// <summary>The stroke width a rule prints with, falling back to the base relation rule when it states none.</summary>
    private static double StrokeWidth(string document, string selector)
    {
        var rule = Regex.Match(document, Regex.Escape(selector) + @"\{[^}]*\}").Value;
        var stated = Regex.Match(rule, "stroke-width:([0-9.]+)");
        var value = stated.Success
            ? stated.Groups[1].Value
            : Regex.Match(document, @"\.edge\{[^}]*stroke-width:([0-9.]+)").Groups[1].Value;

        return double.Parse(value, CultureInfo.InvariantCulture);
    }

    private static List<JsonElement> Edges(string island) =>
        [.. JsonDocument.Parse(island).RootElement.GetProperty("edges").EnumerateArray()];

    private static List<JsonElement> Nodes(string island) =>
        [.. JsonDocument.Parse(island).RootElement.GetProperty("nodes").EnumerateArray()];

    /// <summary>
    /// The three shapes side by side: a plain one-to-many, a child keyed on exactly its referencing
    /// column, and a link table keyed on the two columns it points through.
    /// </summary>
    private static CatalogGraphFixture Shapes()
    {
        var customers = CatalogGraphFixture.TableId("public", "customers");
        var issues = CatalogGraphFixture.TableId("public", "issues");
        var labels = CatalogGraphFixture.TableId("public", "labels");
        var id = CatalogGraphFixture.TableId("public", "issue_labels");

        return CatalogGraphFixture.Create()
            .Table("public", "customers", 40, Column("id", "bigint", isPrimaryKey: true))
                .PrimaryKey("customers_pkey", "id")
            .Table("public", "orders", 1200, Column("id", "bigint", isPrimaryKey: true))
                .PrimaryKey("orders_pkey", "id")
            .Table("public", "user_settings", 40, Column("user_id", "bigint"))
                .PrimaryKey("user_settings_pkey", "user_id")
            .Table("public", "issues", 90, Column("id", "bigint", isPrimaryKey: true))
                .PrimaryKey("issues_pkey", "id")
            .Table("public", "labels", 12, Column("id", "bigint", isPrimaryKey: true))
                .PrimaryKey("labels_pkey", "id")
            .Table("public", "issue_labels", 500, Column("issue_id", "bigint"), Column("label_id", "bigint"))
                .PrimaryKey("issue_labels_pkey", "issue_id", "label_id")
            .Edge(
                CatalogGraphFixture.TableId("public", "orders"),
                customers,
                "fk_orders_customers",
                ["customer_id"],
                ["id"],
                mandatory: true)
            .Edge(
                CatalogGraphFixture.TableId("public", "user_settings"),
                customers,
                "fk_settings_customers",
                ["user_id"],
                ["id"],
                mandatory: true)
            .Edge(id, issues, "fk_issue_labels_issue", ["issue_id"], ["id"], mandatory: true)
            .Edge(id, labels, "fk_issue_labels_label", ["label_id"], ["id"], mandatory: true);
    }

    private static string UnconnectedChip(CatalogGraphModel model) =>
        model.Chips.Single(chip => chip.Kind == EClusterChipKind.Unconnected).Index.ToString();

    private static double Number(Match match, string group) =>
        double.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

    /// <summary>The picture alone, from the viewport group on: the key above it samples the same marks.</summary>
    private static string Picture(string document) =>
        document[document.IndexOf("<g id=\"viewport\"", StringComparison.Ordinal)..];

    /// <summary>The document's own script, which is the last one and the only executable one.</summary>
    private static string Script(string document) =>
        document[(document.LastIndexOf("<script>", StringComparison.Ordinal) + "<script>".Length)..];

    /// <summary>The emitted text between two markers of the script, so a test can name what one path ends in.</summary>
    private static string Between(string document, string opening, string closing)
    {
        var script = Script(document);
        var start = script.IndexOf(opening, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0, $"the script states no {opening}");
        var after = start + opening.Length;
        var end = script.IndexOf(closing, after, StringComparison.Ordinal);

        return end < 0 ? script[after..] : script[after..end];
    }

    private static string ChipHandler(string document) =>
        Between(document, "getElementById(\"chips\").addEventListener", "getElementById(\"query\")");

    private static string SetChipBody(string document) => Between(document, "function setChip(chip, on)", "var host =");

    private static string PlacementStatement(string document) =>
        Between(document, "window.dbclonePlacement = function ()", "function zoomAround");

    /// <summary>
    /// Where the arrow head of every painted line lands: the last point of its path data. The head is the
    /// parent end, so two relations that let go at one place are two entries of the same point — the
    /// merge the port assignment exists to prevent, read straight off the picture the reader is handed.
    /// </summary>
    /// <param name="picture">The viewport's own markup.</param>
    /// <returns>One point per painted line, in edge order.</returns>
    private static List<(double X, double Y)> Heads(string picture)
    {
        var heads = new List<(double X, double Y)>();
        foreach (Match line in Regex.Matches(picture, "<path class=\"edge[^\"]*\" data-e=\"\\d+\" d=\"([^\"]*)\""))
        {
            if (line.Value.Contains("pick", StringComparison.Ordinal))
            {
                continue;
            }

            var numbers = Regex.Matches(line.Groups[1].Value, "-?\\d+(?:\\.\\d+)?")
                .Select(match => double.Parse(match.Value, CultureInfo.InvariantCulture)).ToArray();
            heads.Add((numbers[^2], numbers[^1]));
        }

        return heads;
    }

    private static int Count(string text, string fragment)
    {
        var count = 0;
        var at = text.IndexOf(fragment, StringComparison.Ordinal);
        while (at >= 0)
        {
            count++;
            at = text.IndexOf(fragment, at + fragment.Length, StringComparison.Ordinal);
        }

        return count;
    }

    private static Rendered SmallCatalog(CatalogGraphFixture? fixture = null) =>
        Render(fixture ?? CatalogGraphFixture.Create()
            .Table("public", "orders", 1200, Column("id", "bigint", isPrimaryKey: true))
                .PrimaryKey("orders_pkey", "id")
                .Index(
                    "ix_orders_customer",
                    definition: "CREATE INDEX ix_orders_customer ON public.orders USING btree (customer_id)",
                    columns: ["customer_id"])
                .UniqueKey("uq_orders_external", "external_ref")
                .Check("orders_total_check", "total >= 0")
            .Table("public", "customers", 40, Column("id", "bigint", isPrimaryKey: true))
            .Edge(
                CatalogGraphFixture.TableId("public", "orders"),
                CatalogGraphFixture.TableId("public", "customers"),
                "fk_orders_customers",
                ["customer_id"],
                ["id"],
                mandatory: true,
                onDelete: "CASCADE"));

    /// <summary>A straight chain, one foreign key per table.</summary>
    private static CatalogGraphFixture Chain(int tables)
    {
        var fixture = CatalogGraphFixture.Create().Table("public", "t00", 10, Column("id", "integer", isPrimaryKey: true));
        for (var index = 1; index < tables; index++)
        {
            var name = $"t{index:D2}";
            fixture.Table("public", name, index * 7, Column("id", "integer", isPrimaryKey: true));
            fixture.Edge(
                CatalogGraphFixture.TableId("public", name),
                CatalogGraphFixture.TableId("public", $"t{index - 1:D2}"),
                $"fk_{name}",
                ["customer_id"],
                ["id"],
                mandatory: true,
                onDelete: "CASCADE");
        }

        return fixture;
    }

    /// <summary>A ring of <paramref name="members"/> tables, so the analyzer folds it behind one supernode.</summary>
    private static CatalogGraphFixture Ring(int members)
    {
        var fixture = CatalogGraphFixture.Create();
        for (var index = 0; index < members; index++)
        {
            fixture.Table("public", $"r{index:D2}", 5 + index, Column("id", "integer", isPrimaryKey: true));
        }

        for (var index = 0; index < members; index++)
        {
            fixture.Edge(
                CatalogGraphFixture.TableId("public", $"r{index:D2}"),
                CatalogGraphFixture.TableId("public", $"r{(index + 1) % members:D2}"),
                $"fk_r{index:D2}",
                ["id"],
                ["id"]);
        }

        return fixture;
    }

    /// <summary>One table that every other table names: a hub, and the band of its children under it.</summary>
    private static CatalogGraphFixture Hub(int satellites)
    {
        var fixture = CatalogGraphFixture.Create()
            .Table("public", "hub", 100, Column("id", "integer", isPrimaryKey: true));
        for (var index = 0; index < satellites; index++)
        {
            var name = $"s{index:D2}";
            fixture.Table("public", name, index + 1, Column("id", "integer", isPrimaryKey: true));
            fixture.Edge(
                CatalogGraphFixture.TableId("public", name),
                CatalogGraphFixture.TableId("public", "hub"),
                $"fk_{name}",
                ["hub_id"],
                ["id"]);
        }

        return fixture;
    }

    private static RelationshipColumnView Column(string name, string type, bool isPrimaryKey = false) =>
        new(name, type, false, isPrimaryKey, false, false, null);

    private static Rendered Render(CatalogGraphFixture fixture, string? preferredFocusId = null)
    {
        var view = fixture.Build();
        var model = new CatalogGraphAnalyzer().Analyze(view, preferredFocusId);
        var layout = new GraphLayoutEngine().Compute(model).Layout!;
        var document = new CatalogGraphHtmlRenderer().Render(view, model, layout, Moment);

        return new Rendered(view, model, document, IslandOf(document));
    }

    /// <summary>
    /// A page drawn for a selection, assembled the way the application assembles one: the switched-off tables
    /// are left out of the arrangement and the renderer is handed the whole catalog, so the document states
    /// every table and the bar offers the switch the reader turned off (refactor 23, D1).
    /// </summary>
    private static Rendered RenderSelection(CatalogGraphFixture fixture, int offChip)
    {
        var view = fixture.Build();
        var result = Builder().Build(view, new HashSet<int> { offChip });
        result.IsSuccess.Should().BeTrue($"the picture is drawn, not refused: {result.Failure?.Message}");
        var document = result.Document!.Html;

        return new Rendered(view, new CatalogGraphAnalyzer().Analyze(view), document, IslandOf(document));
    }

    private static RelationshipDocumentBuilder Builder() =>
        new(new CatalogGraphAnalyzer(), new GraphLayoutEngine(), new CatalogGraphHtmlRenderer());

    /// <summary>The chips every card states, in the order the picture draws them.</summary>
    private static List<string> PrintedClaims(string document)
    {
        var claims = new List<string>();
        foreach (Match card in Regex.Matches(document, "data-n=\"\\d+\" data-c=\"([^\"]*)\""))
        {
            claims.Add(card.Groups[1].Value);
        }

        return claims;
    }

    private static string IslandOf(string document)
    {
        var start = document.IndexOf("id=\"data\">", StringComparison.Ordinal) + "id=\"data\">".Length;
        var end = document.IndexOf("</script>", start, StringComparison.Ordinal);

        return document[start..end];
    }

    private sealed record Rendered(
        RelationshipGraphView View,
        CatalogGraphModel Model,
        string Document,
        string Island);
}
